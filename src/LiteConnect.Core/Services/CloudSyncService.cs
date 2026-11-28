using System.Text.Json;
using LiteConnect.Core.Abstractions;

namespace LiteConnect.Core.Services;

public sealed class CloudSyncConfig
{
    public string SyncFolder { get; set; } = string.Empty;
    public DateTimeOffset? LastSyncUtc { get; set; }
}

/// <summary>
/// Provides encrypted cloud folder sync (e.g. OneDrive, Google Drive, Dropbox) by
/// pushing and pulling password-protected <c>.lcx</c> bundles (Phase 4).
/// </summary>
public sealed class CloudSyncService
{
    private const string BundleFileName = "liteconnect-sync.lcx";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _configPath;
    private readonly IExportService _exportService;
    private readonly IImportService _importService;

    public CloudSyncService(
        IAppEnvironment environment,
        IExportService exportService,
        IImportService importService)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _importService = importService ?? throw new ArgumentNullException(nameof(importService));
        _configPath = Path.Combine(environment.DataDirectory, "cloud_sync.json");
    }

    public CloudSyncConfig LoadConfig()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var cfg = JsonSerializer.Deserialize<CloudSyncConfig>(File.ReadAllText(_configPath), JsonOptions);
                if (cfg is not null)
                    return cfg;
            }
        }
        catch { }

        return new CloudSyncConfig();
    }

    public void SaveConfig(CloudSyncConfig config)
    {
        string? dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(config, JsonOptions));
    }

    public async Task<string> PushAsync(string syncFolder, string syncPassword, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(syncFolder))
            throw new ArgumentException("Sync folder is required.", nameof(syncFolder));
        if (string.IsNullOrEmpty(syncPassword))
            throw new ArgumentException("Sync encryption password is required.", nameof(syncPassword));

        Directory.CreateDirectory(syncFolder);
        string bundlePath = Path.Combine(syncFolder, BundleFileName);

        await using var fs = File.Create(bundlePath);
        await _exportService.ExportAsync(
            new ExportOptions(
                ConnectionIds: null,
                Format: ExportFormat.EncryptedLcx,
                IncludeCredentials: true,
                IncludeSshKeys: true,
                IncludeRecordingSettings: true,
                PreserveFolderStructure: true,
                Password: syncPassword),
            fs,
            ct);

        var cfg = LoadConfig();
        cfg.SyncFolder = syncFolder;
        cfg.LastSyncUtc = DateTimeOffset.UtcNow;
        SaveConfig(cfg);

        return bundlePath;
    }

    public async Task<ImportResult> PullAsync(
        string syncFolder,
        string syncPassword,
        ConflictResolution resolution = ConflictResolution.Overwrite,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(syncFolder))
            throw new ArgumentException("Sync folder is required.", nameof(syncFolder));

        string bundlePath = Path.Combine(syncFolder, BundleFileName);
        if (!File.Exists(bundlePath))
            throw new FileNotFoundException($"No sync bundle found at '{bundlePath}'.", bundlePath);

        await using var fs = File.OpenRead(bundlePath);
        var preview = await _importService.PreviewAsync(fs, syncPassword, fileNameHint: BundleFileName, ct: ct);
        var result = await _importService.ImportAsync(preview, new ImportOptions(resolution), ct);

        var cfg = LoadConfig();
        cfg.SyncFolder = syncFolder;
        cfg.LastSyncUtc = DateTimeOffset.UtcNow;
        SaveConfig(cfg);

        return result;
    }
}
