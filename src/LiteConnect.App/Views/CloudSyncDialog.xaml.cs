using System.Windows;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Services;

namespace LiteConnect.App.Views;

public partial class CloudSyncDialog : Window
{
    private readonly CloudSyncService _syncService;
    public bool PulledChanges { get; private set; }

    public CloudSyncDialog(CloudSyncService syncService)
    {
        InitializeComponent();
        _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));

        var cfg = _syncService.LoadConfig();
        TxtSyncFolder.Text = cfg.SyncFolder;
        if (cfg.LastSyncUtc is { } last)
            TxtStatus.Text = $"Last sync: {last.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
    }

    private void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Select Cloud Sync Folder (OneDrive, Google Drive, etc.)",
            SelectedPath = TxtSyncFolder.Text
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            TxtSyncFolder.Text = dlg.SelectedPath;
    }

    private async void BtnPush_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = await _syncService.PushAsync(TxtSyncFolder.Text.Trim(), PwdSync.Password);
            TxtStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
            TxtStatus.Text = $"Pushed encrypted sync bundle to {path}";
        }
        catch (Exception ex)
        {
            TxtStatus.Foreground = System.Windows.Media.Brushes.Salmon;
            TxtStatus.Text = $"Push failed: {ex.Message}";
        }
    }

    private async void BtnPull_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var res = await _syncService.PullAsync(TxtSyncFolder.Text.Trim(), PwdSync.Password, ConflictResolution.Overwrite);
            PulledChanges = true;
            TxtStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
            TxtStatus.Text = $"Pulled: {res.ImportedCount} imported, {res.OverwrittenCount} updated, {res.SkippedCount} skipped.";
        }
        catch (Exception ex)
        {
            TxtStatus.Foreground = System.Windows.Media.Brushes.Salmon;
            TxtStatus.Text = $"Pull failed: {ex.Message}";
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => DialogResult = PulledChanges;
}
