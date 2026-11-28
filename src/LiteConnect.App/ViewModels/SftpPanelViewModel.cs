using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiteConnect.App.Views;
using LiteConnect.Core.Models;
using LiteConnect.Protocols.Ssh;
using Renci.SshNet;

namespace LiteConnect.App.ViewModels;

/// <summary>
/// ViewModel for the integrated SFTP side panel inside an SSH tab (Phase 2).
/// Manages a dedicated <see cref="SftpClient"/> sharing the SSH session's target
/// connection settings, proxy, jump host, and verified host key.
/// </summary>
public sealed partial class SftpPanelViewModel : ObservableObject, IDisposable
{
    private readonly SshSession _sshSession;
    private readonly SemaphoreSlim _sftpLock = new(1, 1);
    private SftpClient? _sftpClient;
    private string _homeDirectory = "/";
    private bool _disposed;

    [ObservableProperty]
    private string _currentPath = "/";

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "SFTP ready";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameSelectedCommand))]
    private SftpFileItem? _selectedItem;

    public ObservableCollection<SftpFileItem> Items { get; } = [];

    public SftpPanelViewModel(SshSession sshSession)
    {
        _sshSession = sshSession ?? throw new ArgumentNullException(nameof(sshSession));
    }

    /// <summary>
    /// Connects SFTP if not already connected and loads the current directory.
    /// </summary>
    public async Task EnsureConnectedAndLoadAsync()
    {
        if (_disposed || _sshSession.State != SessionState.Connected)
            return;

        if (_sftpClient is { IsConnected: true })
        {
            if (Items.Count == 0)
                await LoadDirectoryAsync(CurrentPath);
            return;
        }

        await _sftpLock.WaitAsync();
        try
        {
            if (_disposed || _sshSession.State != SessionState.Connected)
                return;

            IsBusy = true;
            StatusText = "Opening SFTP channel…";

            var client = await Task.Run(() =>
            {
                var c = _sshSession.CreateSftpClient();
                c.Connect();
                return c;
            });

            _sftpClient?.Dispose();
            _sftpClient = client;
            _homeDirectory = NormalizeRemotePath(client.WorkingDirectory);
            CurrentPath = _homeDirectory;
            IsConnected = true;
        }
        catch (Exception ex)
        {
            IsConnected = false;
            StatusText = $"SFTP error: {ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }

        await LoadDirectoryAsync(CurrentPath);
    }

    public void Disconnect()
    {
        IsConnected = false;
        Items.Clear();
        StatusText = "SFTP disconnected";

        if (_sftpClient is not null)
        {
            try { if (_sftpClient.IsConnected) _sftpClient.Disconnect(); } catch { }
            try { _sftpClient.Dispose(); } catch { }
            _sftpClient = null;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await EnsureConnectedAndLoadAsync();
        if (IsConnected)
            await LoadDirectoryAsync(CurrentPath);
    }

    [RelayCommand]
    private async Task NavigateHomeAsync()
    {
        if (!IsConnected)
            await EnsureConnectedAndLoadAsync();
        if (IsConnected)
            await LoadDirectoryAsync(_homeDirectory);
    }

    [RelayCommand]
    private async Task NavigateUpAsync()
    {
        if (!IsConnected || CurrentPath == "/")
            return;

        string parent = GetParentPath(CurrentPath);
        await LoadDirectoryAsync(parent);
    }

    [RelayCommand]
    private async Task NavigateToPathAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPath))
            return;

        if (!IsConnected)
            await EnsureConnectedAndLoadAsync();
        if (IsConnected)
            await LoadDirectoryAsync(NormalizeRemotePath(CurrentPath));
    }

    public async Task OpenItemAsync(SftpFileItem? item)
    {
        if (item is null)
            return;

        if (item.IsDirectory || item.IsParentEntry)
        {
            await LoadDirectoryAsync(item.FullPath);
        }
        else
        {
            SelectedItem = item;
            await DownloadSelectedAsync();
        }
    }

    [RelayCommand]
    private async Task UploadFilesAsync()
    {
        if (!IsConnected)
            await EnsureConnectedAndLoadAsync();
        if (!IsConnected)
            return;

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Upload to {CurrentPath}",
            Multiselect = true
        };

        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
        {
            await UploadFilePathsAsync(dlg.FileNames);
        }
    }

    /// <summary>
    /// Uploads one or more local files (from file dialog or drag-and-drop) into <see cref="CurrentPath"/>.
    /// </summary>
    public async Task UploadFilePathsAsync(IEnumerable<string> localPaths)
    {
        var files = localPaths.Where(File.Exists).ToList();
        if (files.Count == 0)
            return;

        if (!IsConnected)
            await EnsureConnectedAndLoadAsync();
        if (!IsConnected || _sftpClient is null)
            return;

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            int uploaded = 0;
            foreach (var localPath in files)
            {
                string fileName = Path.GetFileName(localPath);
                string remotePath = CombineRemotePath(CurrentPath, fileName);
                StatusText = $"Uploading {fileName}…";

                await Task.Run(() =>
                {
                    using var fs = File.OpenRead(localPath);
                    _sftpClient.UploadFile(fs, remotePath, canOverride: true);
                });
                uploaded++;
            }

            StatusText = $"Uploaded {uploaded} file(s)";
        }
        catch (Exception ex)
        {
            StatusText = $"Upload failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }

        await LoadDirectoryAsync(CurrentPath);
    }

    [RelayCommand(CanExecute = nameof(CanDownloadSelected))]
    private async Task DownloadSelectedAsync()
    {
        if (SelectedItem is not { IsDirectory: false, IsParentEntry: false } item || _sftpClient is null)
            return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Download {item.Name}",
            FileName = item.Name
        };

        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FileName))
            return;

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            StatusText = $"Downloading {item.Name}…";

            await Task.Run(() =>
            {
                using var fs = File.Create(dlg.FileName);
                _sftpClient.DownloadFile(item.FullPath, fs);
            });

            StatusText = $"Downloaded {item.Name}";
        }
        catch (Exception ex)
        {
            StatusText = $"Download failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }
    }

    private bool CanDownloadSelected() =>
        SelectedItem is { IsDirectory: false, IsParentEntry: false };

    [RelayCommand]
    private async Task CreateFolderAsync()
    {
        if (!IsConnected)
            await EnsureConnectedAndLoadAsync();
        if (!IsConnected || _sftpClient is null)
            return;

        var dlg = new TextPromptDialog("New Remote Folder", $"Create folder inside {CurrentPath}:", "new-folder");
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.InputText))
            return;

        string targetPath = CombineRemotePath(CurrentPath, dlg.InputText);

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            StatusText = $"Creating {dlg.InputText}…";
            await Task.Run(() => _sftpClient.CreateDirectory(targetPath));
            StatusText = $"Created {dlg.InputText}";
        }
        catch (Exception ex)
        {
            StatusText = $"Create folder failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }

        await LoadDirectoryAsync(CurrentPath);
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task RenameSelectedAsync()
    {
        if (SelectedItem is not { IsParentEntry: false } item || _sftpClient is null)
            return;

        var dlg = new TextPromptDialog("Rename", $"New name for '{item.Name}':", item.Name);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.InputText) || dlg.InputText == item.Name)
            return;

        string newPath = CombineRemotePath(CurrentPath, dlg.InputText);

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            StatusText = $"Renaming {item.Name}…";
            await Task.Run(() => _sftpClient.RenameFile(item.FullPath, newPath));
            StatusText = $"Renamed to {dlg.InputText}";
        }
        catch (Exception ex)
        {
            StatusText = $"Rename failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }

        await LoadDirectoryAsync(CurrentPath);
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedItem is not { IsParentEntry: false } item || _sftpClient is null)
            return;

        string kind = item.IsDirectory ? "folder" : "file";
        var confirm = System.Windows.MessageBox.Show(
            $"Delete remote {kind} '{item.Name}'?",
            "Confirm Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            StatusText = $"Deleting {item.Name}…";
            await Task.Run(() =>
            {
                if (item.IsDirectory)
                    _sftpClient.DeleteDirectory(item.FullPath);
                else
                    _sftpClient.DeleteFile(item.FullPath);
            });
            StatusText = $"Deleted {item.Name}";
        }
        catch (Exception ex)
        {
            StatusText = $"Delete failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }

        await LoadDirectoryAsync(CurrentPath);
    }

    private bool CanModifySelected() =>
        SelectedItem is { IsParentEntry: false };

    private async Task LoadDirectoryAsync(string path)
    {
        if (_disposed || _sftpClient is not { IsConnected: true })
            return;

        string normalized = NormalizeRemotePath(path);

        await _sftpLock.WaitAsync();
        try
        {
            IsBusy = true;
            StatusText = $"Loading {normalized}…";

            var entries = await Task.Run(() =>
            {
                var raw = _sftpClient.ListDirectory(normalized);
                var list = new List<SftpFileItem>();

                if (normalized != "/")
                {
                    list.Add(new SftpFileItem(
                        "..",
                        GetParentPath(normalized),
                        IsDirectory: true,
                        IsParentEntry: true,
                        Size: 0,
                        LastModified: DateTime.MinValue,
                        PermissionsText: string.Empty));
                }

                var ordered = raw
                    .Where(f => f.Name is not "." and not "..")
                    .OrderByDescending(f => f.IsDirectory)
                    .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);

                foreach (var f in ordered)
                {
                    list.Add(new SftpFileItem(
                        f.Name,
                        f.FullName,
                        f.IsDirectory,
                        IsParentEntry: false,
                        f.Length,
                        f.LastWriteTime,
                        FormatPermissions(f.Attributes)));
                }

                return list;
            });

            CurrentPath = normalized;
            Items.Clear();
            foreach (var entry in entries)
                Items.Add(entry);

            int itemCount = entries.Count(e => !e.IsParentEntry);
            StatusText = $"{itemCount} item(s)";
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _sftpLock.Release();
        }
    }

    private static string NormalizeRemotePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "/";

        string p = path.Replace('\\', '/').Trim();
        if (!p.StartsWith('/'))
            p = "/" + p;
        while (p.Length > 1 && p.EndsWith('/'))
            p = p[..^1];
        return p;
    }

    private static string GetParentPath(string normalizedPath)
    {
        if (normalizedPath == "/")
            return "/";

        int idx = normalizedPath.LastIndexOf('/');
        return idx <= 0 ? "/" : normalizedPath[..idx];
    }

    private static string CombineRemotePath(string directory, string name)
    {
        string dir = NormalizeRemotePath(directory);
        return dir == "/" ? "/" + name : $"{dir}/{name}";
    }

    private static string FormatPermissions(Renci.SshNet.Sftp.SftpFileAttributes attrs)
    {
        char d = attrs.IsDirectory ? 'd' : (attrs.IsSymbolicLink ? 'l' : '-');
        return $"{d}" +
               $"{(attrs.OwnerCanRead ? 'r' : '-')}{(attrs.OwnerCanWrite ? 'w' : '-')}{(attrs.OwnerCanExecute ? 'x' : '-')}" +
               $"{(attrs.GroupCanRead ? 'r' : '-')}{(attrs.GroupCanWrite ? 'w' : '-')}{(attrs.GroupCanExecute ? 'x' : '-')}" +
               $"{(attrs.OthersCanRead ? 'r' : '-')}{(attrs.OthersCanWrite ? 'w' : '-')}{(attrs.OthersCanExecute ? 'x' : '-')}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
        _sftpLock.Dispose();
    }
}
