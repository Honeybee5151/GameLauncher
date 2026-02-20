using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace GameLauncher;

public class UpdateInfo
{
    public string LatestVersion { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public bool NeedsUpdate { get; set; }
}

public class UpdateService
{
    private readonly string _owner;
    private readonly string _repo;
    private readonly string _gameDir;
    private readonly string _versionFile;
    private readonly HttpClient _httpClient;

    private readonly string _webMainDir;
    private static readonly string[] SkipFiles = { "launcher.exe", "local_version.txt" };

    public UpdateService(string owner, string repo, string gameDir)
    {
        _owner = owner;
        _repo = repo;
        _gameDir = gameDir;
        _webMainDir = Path.Combine(gameDir, "WebMain");
        _versionFile = Path.Combine(gameDir, "local_version.txt");

        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("GameLauncher", "1.0"));
        // GitHub API requires User-Agent
    }

    public string? GetLocalVersion()
    {
        if (File.Exists(_versionFile))
            return File.ReadAllText(_versionFile).Trim();
        return null;
    }

    public async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        try
        {
            var url = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";
            var response = await _httpClient.GetAsync(url);

            if (!response.IsSuccessStatusCode)
                return null;

            var json = await response.Content.ReadAsStringAsync();
            var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.GetProperty("tag_name").GetString() ?? "";
            var localVersion = GetLocalVersion();

            // Find update.zip in assets
            string? downloadUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (name.Equals("update.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.GetProperty("browser_download_url").GetString();
                        break;
                    }
                }
            }

            if (downloadUrl == null)
                return null;

            return new UpdateInfo
            {
                LatestVersion = tagName,
                DownloadUrl = downloadUrl,
                NeedsUpdate = !string.Equals(localVersion, tagName, StringComparison.OrdinalIgnoreCase)
            };
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> DownloadUpdateAsync(UpdateInfo updateInfo, IProgress<int>? progress = null)
    {
        try
        {
            var tempPath = Path.Combine(_gameDir, "update_temp.zip");

            using var response = await _httpClient.GetAsync(updateInfo.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
                return null;

            var totalBytes = response.Content.Headers.ContentLength ?? -1;
            long bytesRead = 0;

            await using var contentStream = await response.Content.ReadAsStreamAsync();
            await using var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

            var buffer = new byte[65536];
            int read;

            while ((read = await contentStream.ReadAsync(buffer)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read));
                bytesRead += read;

                if (totalBytes > 0)
                    progress?.Report((int)(bytesRead * 100 / totalBytes));
            }

            return tempPath;
        }
        catch
        {
            return null;
        }
    }

    public Task ApplyUpdateAsync(string zipPath, string newVersion)
    {
        return Task.Run(() =>
        {
            var tempExtractDir = Path.Combine(_gameDir, "_update_extract");

            try
            {
                // Clean up previous extract attempts
                if (Directory.Exists(tempExtractDir))
                    Directory.Delete(tempExtractDir, true);

                // Extract zip
                ZipFile.ExtractToDirectory(zipPath, tempExtractDir, true);

                // The zip might contain files directly or inside a subfolder
                // Detect: if extract dir has exactly one subfolder and no files, use that subfolder
                var extractRoot = tempExtractDir;
                var topDirs = Directory.GetDirectories(tempExtractDir);
                var topFiles = Directory.GetFiles(tempExtractDir);
                if (topDirs.Length == 1 && topFiles.Length == 0)
                    extractRoot = topDirs[0];

                // Copy extracted files to WebMain/ subfolder
                Directory.CreateDirectory(_webMainDir);
                CopyDirectory(extractRoot, _webMainDir);

                // Write version file
                File.WriteAllText(_versionFile, newVersion);
            }
            finally
            {
                // Cleanup
                try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
                try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            }
        });
    }

    private void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var fileName = Path.GetFileName(file);

            // Skip overwriting the launcher itself and version file
            if (SkipFiles.Any(s => fileName.Equals(s, StringComparison.OrdinalIgnoreCase)))
                continue;

            var destFile = Path.Combine(destDir, fileName);
            File.Copy(file, destFile, true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            var dirName = Path.GetFileName(dir);
            CopyDirectory(dir, Path.Combine(destDir, dirName));
        }
    }
}
