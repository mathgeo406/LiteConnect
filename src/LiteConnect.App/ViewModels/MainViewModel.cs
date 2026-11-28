using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiteConnect.App.Services;
using LiteConnect.App.Views;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.ImportExport;
using LiteConnect.Core.Models;
using LiteConnect.Core.Serialization;
using LiteConnect.Core.Services;
using LiteConnect.Protocols.Rdp;
using LiteConnect.Protocols.Serial;
using LiteConnect.Protocols.Ssh;
using LiteConnect.Protocols.Telnet;
using LiteConnect.Protocols.Vnc;

namespace LiteConnect.App.ViewModels;

/// <summary>
/// Root ViewModel bound to <c>MainWindow</c>.
/// Owns the tab strip, Quick Connect bar (with recent connections history),
/// Export/Import commands, and global tab navigation shortcuts.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const int MaxRecentConnections = 10;

    private readonly IConnectionRepository _repository;
    private readonly ICredentialStore _credentialStore;
    private readonly IKnownHostsStore? _knownHostsStore;
    private readonly IAppEnvironment? _appEnvironment;
    private readonly ISessionRecorderFactory? _recorderFactory;
    private readonly IExportService _exportService;
    private readonly IImportService _importService;
    private readonly SnippetStore? _snippetStore;
    private readonly CloudSyncService? _cloudSyncService;
    private readonly PluginLoader? _pluginLoader;

    // ── Sub-ViewModels ──────────────────────────────────────────────────────────

    /// <summary>Connection tree panel ViewModel.</summary>
    public ConnectionTreeViewModel TreeViewModel { get; }

    public MainViewModel(
        ConnectionTreeViewModel treeViewModel,
        IConnectionRepository repository,
        ICredentialStore credentialStore,
        IKnownHostsStore? knownHostsStore = null,
        IAppEnvironment? appEnvironment = null,
        ISessionRecorderFactory? recorderFactory = null,
        IExportService? exportService = null,
        IImportService? importService = null)
    {
        TreeViewModel    = treeViewModel;
        _repository      = repository;
        _credentialStore = credentialStore;
        _knownHostsStore = knownHostsStore;
        _appEnvironment  = appEnvironment;
        _recorderFactory = recorderFactory;

        var defaultImportExport = new ConnectionExportImportService(repository, appEnvironment);
        _exportService = exportService ?? defaultImportExport;
        _importService = importService ?? defaultImportExport;
        _snippetStore  = appEnvironment is not null ? new SnippetStore(appEnvironment) : null;
        if (appEnvironment is not null)
        {
            _cloudSyncService = new CloudSyncService(appEnvironment, _exportService, _importService);
            _pluginLoader = new PluginLoader(appEnvironment);
            _pluginLoader.DiscoverAndLoad();
        }

        TreeViewModel.ConnectionOpenRequested += (_, conn) => _ = OpenSessionAsync(conn);
        LoadRecentConnections();
    }

    // ── Tab collection ──────────────────────────────────────────────────────────

    /// <summary>All open session tabs in the primary pane.</summary>
    public ObservableCollection<ISessionTabViewModel> Tabs { get; } = [];

    /// <summary>Open session tabs in the secondary split pane (Phase 3).</summary>
    public ObservableCollection<ISessionTabViewModel> SecondaryTabs { get; } = [];

    [ObservableProperty]
    private ISessionTabViewModel? _activeTab;

    [ObservableProperty]
    private ISessionTabViewModel? _activeSecondaryTab;

    [ObservableProperty]
    private bool _isSplitViewActive;

    partial void OnActiveTabChanged(ISessionTabViewModel? oldValue, ISessionTabViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsActive = false;
            if (oldValue is SshSessionViewModel oldSsh)
                oldSsh.RecordingStatusUpdated -= OnActiveTabRecordingUpdated;
        }

        if (newValue is not null)
        {
            newValue.IsActive = true;
            if (newValue is SshSessionViewModel newSsh)
                newSsh.RecordingStatusUpdated += OnActiveTabRecordingUpdated;
        }

        RefreshRecordingStatusBar();
    }

    private void OnActiveTabRecordingUpdated(object? sender, EventArgs e)
    {
        RefreshRecordingStatusBar();
    }

    private void RefreshRecordingStatusBar()
    {
        if (ActiveTab is SshSessionViewModel sshTab && sshTab.IsRecording)
        {
            IsActiveTabRecording      = true;
            ActiveRecordingStatusText = sshTab.RecordingStatusText;
        }
        else
        {
            IsActiveTabRecording      = false;
            ActiveRecordingStatusText = string.Empty;
        }
    }

    // ── Quick Connect bar & Recent Connections (Sprint 8.1) ─────────────────────

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickConnectCommand))]
    private string _quickConnectHost = string.Empty;

    [ObservableProperty]
    private string _quickConnectProtocol = "SSH";

    public IReadOnlyList<string> ProtocolOptions { get; } = ["SSH", "RDP", "VNC", "Telnet", "Serial"];

    public ObservableCollection<string> RecentQuickConnections { get; } = [];

    // ── View visibility toggles ─────────────────────────────────────────────────

    [ObservableProperty]
    private bool _isTreePanelVisible = true;

    [ObservableProperty]
    private bool _isStatusBarVisible = true;

    [ObservableProperty]
    private bool _isMultiExecVisible;

    [ObservableProperty]
    private bool _isLightTheme;

    public bool IsDarkTheme => !IsLightTheme;

    partial void OnIsLightThemeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        ThemeService.ApplyTheme(value);
        StatusText = value ? "Switched to Light theme" : "Switched to Dark theme";
    }

    [ObservableProperty]
    private string _multiExecCommandText = string.Empty;

    [ObservableProperty]
    private bool _multiExecAppendNewline = true;

    // ── Status bar ──────────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private bool _isActiveTabRecording;

    [ObservableProperty]
    private string _activeRecordingStatusText = string.Empty;

    public int OpenSessionCount => Tabs.Count + SecondaryTabs.Count;

    // ── Commands ────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void ToggleActiveTabRecording()
    {
        ActiveTab?.ToggleRecordingCommand?.Execute(null);
    }

    [RelayCommand]
    private void CloseActiveTab()
    {
        if (ActiveTab is not null)
            CloseTab(ActiveTab);
    }

    [RelayCommand]
    private void NextTab()
    {
        if (Tabs.Count <= 1 || ActiveTab is null)
            return;

        int idx = Tabs.IndexOf(ActiveTab);
        ActiveTab = Tabs[(idx + 1) % Tabs.Count];
    }

    [RelayCommand]
    private void PreviousTab()
    {
        if (Tabs.Count <= 1 || ActiveTab is null)
            return;

        int idx = Tabs.IndexOf(ActiveTab);
        ActiveTab = Tabs[(idx - 1 + Tabs.Count) % Tabs.Count];
    }

    [RelayCommand]
    private void SelectTabByIndex(string? indexParam)
    {
        if (!int.TryParse(indexParam, out int oneBased) || oneBased < 1)
            return;

        int zeroBased = oneBased - 1;
        if (zeroBased < Tabs.Count)
            ActiveTab = Tabs[zeroBased];
    }

    public void MoveTab(ISessionTabViewModel source, ISessionTabViewModel target)
    {
        if (ReferenceEquals(source, target))
            return;

        int oldIndex = Tabs.IndexOf(source);
        int newIndex = Tabs.IndexOf(target);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex)
            return;

        Tabs.Move(oldIndex, newIndex);
        ActiveTab = source;
    }

    [RelayCommand]
    private void CloseTab(ISessionTabViewModel? tab)
    {
        if (tab is null) return;

        if (tab is SshSessionViewModel sshVm)
            sshVm.RecordingStatusUpdated -= OnActiveTabRecordingUpdated;

        var idx = Tabs.IndexOf(tab);
        if (idx >= 0)
        {
            Tabs.Remove(tab);
            if (ActiveTab == tab)
                ActiveTab = Tabs.Count > 0 ? Tabs[Math.Max(0, idx - 1)] : null;
        }
        else
        {
            var secIdx = SecondaryTabs.IndexOf(tab);
            if (secIdx >= 0)
            {
                SecondaryTabs.Remove(tab);
                if (ActiveSecondaryTab == tab)
                    ActiveSecondaryTab = SecondaryTabs.Count > 0 ? SecondaryTabs[Math.Max(0, secIdx - 1)] : null;
            }
            if (SecondaryTabs.Count == 0)
                IsSplitViewActive = false;
        }

        try { tab.Dispose(); } catch { /* best-effort cleanup */ }

        OnPropertyChanged(nameof(OpenSessionCount));
        RefreshRecordingStatusBar();
        int total = Tabs.Count + SecondaryTabs.Count;
        StatusText = total == 0 ? "Ready" : $"{total} session(s) open";
    }

    [RelayCommand]
    private void ToggleSplitView()
    {
        if (IsSplitViewActive)
        {
            // Move all secondary tabs back to primary
            foreach (var t in SecondaryTabs.ToList())
            {
                SecondaryTabs.Remove(t);
                Tabs.Add(t);
                ActiveTab = t;
            }
            ActiveSecondaryTab = null;
            IsSplitViewActive = false;
        }
        else if (Tabs.Count > 1 && ActiveTab is not null)
        {
            MoveTabToSplitPane(ActiveTab);
        }
        else
        {
            IsSplitViewActive = true;
        }
    }

    [RelayCommand]
    private void MoveTabToSplitPane(ISessionTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null)
            return;

        if (Tabs.Contains(tab))
        {
            Tabs.Remove(tab);
            SecondaryTabs.Add(tab);
            ActiveSecondaryTab = tab;
            if (ActiveTab == tab)
                ActiveTab = Tabs.FirstOrDefault();
            IsSplitViewActive = true;
        }
        else if (SecondaryTabs.Contains(tab))
        {
            SecondaryTabs.Remove(tab);
            Tabs.Add(tab);
            ActiveTab = tab;
            if (ActiveSecondaryTab == tab)
                ActiveSecondaryTab = SecondaryTabs.FirstOrDefault();
            if (SecondaryTabs.Count == 0)
                IsSplitViewActive = false;
        }
    }

    [RelayCommand]
    private void SetDarkTheme() => IsLightTheme = false;

    [RelayCommand]
    private void SetLightTheme() => IsLightTheme = true;

    [RelayCommand(CanExecute = nameof(CanQuickConnect))]
    private async Task QuickConnectAsync()
    {
        var fallbackProto = Enum.TryParse<ProtocolType>(QuickConnectProtocol, ignoreCase: true, out var p)
            ? p
            : ProtocolType.SSH;

        if (!QuickConnectParser.TryParse(QuickConnectHost, fallbackProto, out var target) || target is null)
            return;

        if (target.ProtocolAutoDetected)
        {
            QuickConnectProtocol = target.Protocol.ToString();
        }

        AddRecentConnection(QuickConnectHost.Trim());

        var adhoc = new ConnectionInfo
        {
            Name     = target.Hostname,
            Hostname = target.Hostname,
            Port     = target.Port,
            Username = target.Username,
            Domain   = target.Domain,
            Protocol = target.Protocol
        };

        await OpenSessionAsync(adhoc);
    }

    private bool CanQuickConnect() => !string.IsNullOrWhiteSpace(QuickConnectHost);

    // ── Export / Import Commands (Sprint 7.5) ───────────────────────────────────

    [RelayCommand]
    private void ExportConnections()
    {
        IReadOnlyList<Guid>? selectedIds = null;
        string? selectedLabel = null;

        if (TreeViewModel.SelectedNode is { } node)
        {
            selectedLabel = node.DisplayName;
            var ids = new List<Guid>();
            CollectNodeConnectionIds(node, ids);
            if (ids.Count > 0)
                selectedIds = ids;
        }

        var dlg = new ExportConnectionsDialog(_exportService, selectedIds, selectedLabel);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() == true)
        {
            StatusText = "Connections exported successfully";
        }
    }

    [RelayCommand]
    private async Task ImportConnectionsAsync()
    {
        var dlg = new ImportConnectionsDialog(_importService);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() == true && dlg.Result is { } res)
        {
            await TreeViewModel.LoadTreeAsync();
            StatusText = $"Imported {res.ImportedCount} connection(s), overwritten {res.OverwrittenCount}, skipped {res.SkippedCount}";
        }
    }

    private static void CollectNodeConnectionIds(TreeNodeViewModel node, List<Guid> ids)
    {
        if (!node.IsGroup && node.Connection is not null)
        {
            ids.Add(node.Connection.Id);
            return;
        }

        foreach (var child in node.Children)
        {
            CollectNodeConnectionIds(child, ids);
        }
    }

    [RelayCommand]
    private void ToggleMultiExec() => IsMultiExecVisible = !IsMultiExecVisible;

    [RelayCommand]
    private async Task ExecuteMultiExecAsync()
    {
        if (string.IsNullOrEmpty(MultiExecCommandText))
            return;

        string payload = MultiExecAppendNewline
            ? MultiExecCommandText + "\r"
            : MultiExecCommandText;

        var sshTargets = Tabs
            .OfType<SshSessionViewModel>()
            .Where(t => t.State == SessionState.Connected)
            .ToList();

        if (sshTargets.Count == 0)
        {
            StatusText = "No connected SSH sessions to broadcast to";
            return;
        }

        foreach (var target in sshTargets)
        {
            await target.Session.SendTextAsync(payload);
        }

        StatusText = $"Broadcast command to {sshTargets.Count} SSH session(s)";
        MultiExecCommandText = string.Empty;
    }

    [RelayCommand]
    private async Task OpenSnippetsAsync()
    {
        if (_snippetStore is null)
            return;

        var connectedSsh = Tabs
            .OfType<SshSessionViewModel>()
            .Where(t => t.State == SessionState.Connected)
            .ToList();

        bool hasActiveSsh = ActiveTab is SshSessionViewModel { State: SessionState.Connected };

        var dlg = new SnippetsDialog(_snippetStore, hasActiveSsh, connectedSsh.Count);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() != true || dlg.SelectedToExecute is not { } snippet)
            return;

        string payload = snippet.AppendNewline
            ? snippet.Command + "\r"
            : snippet.Command;

        if (dlg.BroadcastToAll)
        {
            foreach (var target in connectedSsh)
                await target.Session.SendTextAsync(payload);

            StatusText = $"Ran snippet '{snippet.Name}' on {connectedSsh.Count} SSH session(s)";
        }
        else if (ActiveTab is SshSessionViewModel { State: SessionState.Connected } activeSsh)
        {
            await activeSsh.Session.SendTextAsync(payload);
            StatusText = $"Ran snippet '{snippet.Name}' in {activeSsh.DisplayName}";
        }
    }

    [RelayCommand]
    private void OpenSecuritySettings()
    {
        if (_credentialStore is not SqlCipherCredentialStore sqlCipherStore)
            return;

        var dlg = new SecuritySettingsDialog(sqlCipherStore);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        dlg.ShowDialog();
    }

    [RelayCommand]
    private void OpenWakeOnLan()
    {
        var dlg = new WakeOnLanDialog();
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        dlg.ShowDialog();
    }

    [RelayCommand]
    private void OpenSshKeyManager()
    {
        var dlg = new SshKeyManagerDialog();
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        dlg.ShowDialog();
    }

    [RelayCommand]
    private async Task OpenCloudSyncAsync()
    {
        if (_cloudSyncService is null)
            return;

        var dlg = new CloudSyncDialog(_cloudSyncService);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        if (dlg.ShowDialog() == true)
        {
            await TreeViewModel.LoadTreeAsync();
            StatusText = "Cloud sync completed";
        }
    }

    [RelayCommand]
    private void OpenPlugins()
    {
        if (_pluginLoader is null)
            return;

        var dlg = new PluginsDialog(_pluginLoader);
        if (System.Windows.Application.Current?.MainWindow is { } owner)
            dlg.Owner = owner;

        dlg.ShowDialog();
    }

    // ── Session factory / tab launcher (Sprint 3.5, 4.7, 5.1, 6.2) ──────────────

    /// <summary>
    /// Resolves effective credentials (Connection → Group → Global) and opens a protocol session tab.
    /// </summary>
    public async Task OpenSessionAsync(ConnectionInfo connection)
    {
        var effectiveConnection = await CredentialResolver.ResolveEffectiveAsync(
            connection,
            _repository,
            _credentialStore);

        if (effectiveConnection.WakeOnLanEnabled && !string.IsNullOrWhiteSpace(effectiveConnection.MacAddress))
        {
            try
            {
                await WakeOnLanService.SendMagicPacketAsync(effectiveConnection.MacAddress);
                StatusText = $"Sent Wake-on-LAN packet to {effectiveConnection.MacAddress}";
            }
            catch { }
        }

        // Prompt for credentials if username or password is missing (Quick Connect, ad-hoc, etc.)
        if (effectiveConnection.Protocol is ProtocolType.SSH or ProtocolType.RDP)
        {
            bool needsUsername = string.IsNullOrWhiteSpace(effectiveConnection.Username);
            bool needsPassword = string.IsNullOrEmpty(effectiveConnection.Password)
                && string.IsNullOrWhiteSpace(effectiveConnection.PrivateKeyPath);

            if (needsUsername || needsPassword)
            {
                var dlg = new CredentialPromptDialog(
                    effectiveConnection.Hostname,
                    effectiveConnection.Protocol,
                    effectiveConnection.Username,
                    effectiveConnection.Domain);

                if (System.Windows.Application.Current?.MainWindow is { } owner)
                    dlg.Owner = owner;

                if (dlg.ShowDialog() != true)
                    return; // User cancelled

                effectiveConnection.Username = dlg.Username;
                effectiveConnection.Password = dlg.Password;
                if (!string.IsNullOrWhiteSpace(dlg.Domain))
                    effectiveConnection.Domain = dlg.Domain;
            }
        }

        if (effectiveConnection.Protocol == ProtocolType.RDP)
        {
            var rdpSession = new RdpSession();
            var rdpVm      = new RdpSessionViewModel(rdpSession, effectiveConnection, CloseTabCommand, _repository);
            AddTab(rdpVm);
            await rdpVm.ConnectAsync();
        }
        else if (effectiveConnection.Protocol == ProtocolType.SSH)
        {
            var sshSession = new SshSession(_knownHostsStore);
            var recorder   = _recorderFactory?.CreateRecorder();
            var sshVm      = new SshSessionViewModel(
                sshSession,
                effectiveConnection,
                CloseTabCommand,
                _repository,
                _appEnvironment,
                recorder);
            AddTab(sshVm);
            await sshVm.ConnectAsync();
        }
        else if (effectiveConnection.Protocol == ProtocolType.Telnet)
        {
            var telnetSession = new TelnetSession();
            var telnetVm      = new TelnetSessionViewModel(telnetSession, effectiveConnection, CloseTabCommand, _repository);
            AddTab(telnetVm);
            await telnetVm.ConnectAsync();
        }
        else if (effectiveConnection.Protocol == ProtocolType.VNC)
        {
            var vncSession = new VncSession();
            var vncVm      = new VncSessionViewModel(vncSession, effectiveConnection, CloseTabCommand, _repository);
            AddTab(vncVm);
            await vncVm.ConnectAsync();
        }
        else if (effectiveConnection.Protocol == ProtocolType.Serial)
        {
            var serialSession = new SerialSession();
            var serialVm      = new SerialSessionViewModel(serialSession, effectiveConnection, CloseTabCommand, _repository);
            AddTab(serialVm);
            await serialVm.ConnectAsync();
        }
        else
        {
            var placeholder = new PlaceholderTabViewModel(effectiveConnection, CloseTabCommand);
            AddTab(placeholder);
        }
    }

    /// <summary>
    /// Add a tab and make it active.
    /// </summary>
    public void AddTab(ISessionTabViewModel tab)
    {
        Tabs.Add(tab);
        ActiveTab = tab;
        OnPropertyChanged(nameof(OpenSessionCount));
        StatusText = $"{Tabs.Count} session(s) open";
    }

    // ── Recent Quick Connections persistence ────────────────────────────────────

    private string GetRecentConnectionsFilePath()
    {
        string dir = _appEnvironment?.DataDirectory ?? Path.Combine(AppContext.BaseDirectory, "data");
        return Path.Combine(dir, "recent_connections.json");
    }

    private void LoadRecentConnections()
    {
        try
        {
            string path = GetRecentConnectionsFilePath();
            if (!File.Exists(path))
                return;

            string json = File.ReadAllText(path);
            var list = ConnectionSettingsSerializer.Deserialize<List<string>>(json);
            if (list is null)
                return;

            RecentQuickConnections.Clear();
            foreach (var item in list.Take(MaxRecentConnections))
            {
                if (!string.IsNullOrWhiteSpace(item))
                    RecentQuickConnections.Add(item);
            }
        }
        catch
        {
            // Ignore corrupt recent history file
        }
    }

    private void AddRecentConnection(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
            return;

        for (int i = RecentQuickConnections.Count - 1; i >= 0; i--)
        {
            if (string.Equals(RecentQuickConnections[i], entry, StringComparison.OrdinalIgnoreCase))
                RecentQuickConnections.RemoveAt(i);
        }

        RecentQuickConnections.Insert(0, entry);
        while (RecentQuickConnections.Count > MaxRecentConnections)
        {
            RecentQuickConnections.RemoveAt(RecentQuickConnections.Count - 1);
        }

        try
        {
            string path = GetRecentConnectionsFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string? json = ConnectionSettingsSerializer.Serialize(RecentQuickConnections.ToList());
            if (json is not null)
                File.WriteAllText(path, json);
        }
        catch
        {
            // Ignore write errors
        }
    }
}
