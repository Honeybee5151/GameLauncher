using System.Diagnostics;
using System.IO;
using System.Windows;

namespace GameLauncher;

public partial class MainWindow : Window
{
    private readonly UpdateService _updateService;
    private readonly string _gameDir;

    public MainWindow()
    {
        InitializeComponent();

        // Launcher sits one level above WebMain/
        _gameDir = AppDomain.CurrentDomain.BaseDirectory;
        _updateService = new UpdateService(
            "Honeybee5151",
            "PROXIMITY_CHAT_PRODUCTION_CLIENT_1",
            _gameDir
        );

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            // Show current local version
            var localVersion = _updateService.GetLocalVersion();
            VersionLabel.Text = localVersion != null ? $"Local: {localVersion}" : "No version installed";

            // Check for updates
            StatusText.Text = "Checking for updates...";
            var updateInfo = await _updateService.CheckForUpdateAsync();

            if (updateInfo == null)
            {
                // No release found or API error
                StatusText.Text = "Could not check for updates. Play anyway?";
                PlayButton.IsEnabled = File.Exists(Path.Combine(_gameDir, "WebMain", "WebMain.exe"));
                return;
            }

            if (!updateInfo.NeedsUpdate)
            {
                StatusText.Text = "Game is up to date!";
                VersionLabel.Text = $"Version: {updateInfo.LatestVersion}";
                PlayButton.IsEnabled = true;
                return;
            }

            // Download update
            StatusText.Text = $"Downloading {updateInfo.LatestVersion}...";
            ProgressBar.IsIndeterminate = false;

            var progress = new Progress<int>(percent =>
            {
                ProgressBar.Value = percent;
                StatusText.Text = $"Downloading {updateInfo.LatestVersion}... {percent}%";
            });

            var zipPath = await _updateService.DownloadUpdateAsync(updateInfo, progress);

            if (zipPath == null)
            {
                StatusText.Text = "Download failed. Play anyway?";
                PlayButton.IsEnabled = File.Exists(Path.Combine(_gameDir, "WebMain", "WebMain.exe"));
                return;
            }

            // Apply update
            StatusText.Text = "Applying update...";
            ProgressBar.IsIndeterminate = true;

            await _updateService.ApplyUpdateAsync(zipPath, updateInfo.LatestVersion);

            StatusText.Text = "Update complete!";
            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 100;
            VersionLabel.Text = $"Version: {updateInfo.LatestVersion}";
            PlayButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            PlayButton.IsEnabled = File.Exists(Path.Combine(_gameDir, "WebMain", "WebMain.exe"));
        }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        var webMainPath = Path.Combine(_gameDir, "WebMain", "WebMain.exe");
        if (File.Exists(webMainPath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = webMainPath,
                WorkingDirectory = Path.Combine(_gameDir, "WebMain"),
                UseShellExecute = true
            });
            Application.Current.Shutdown();
        }
        else
        {
            MessageBox.Show("WebMain.exe not found!", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
