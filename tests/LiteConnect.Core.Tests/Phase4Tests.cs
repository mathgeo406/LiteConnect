using FluentAssertions;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Data;
using LiteConnect.Core.ImportExport;
using LiteConnect.Core.Models;
using LiteConnect.Core.Services;

namespace LiteConnect.Core.Tests;

public sealed class Phase4Tests : IDisposable
{
    private readonly string _tempDir;
    private readonly IAppEnvironment _env;

    public Phase4Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"LiteConnect_P4_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _env = new TestAppEnvironment(_tempDir);
    }

    [Fact]
    public void WakeOnLan_BuildMagicPacket_ProducesValid102BytePayload()
    {
        byte[] mac = WakeOnLanService.ParseMacAddress("AA:BB:CC:DD:EE:FF");
        byte[] packet = WakeOnLanService.BuildMagicPacket(mac);

        packet.Length.Should().Be(102);
        packet[..6].Should().OnlyContain(b => b == 0xFF);
        packet[6..12].Should().Equal(0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF);
        packet[96..102].Should().Equal(0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF);
    }

    [Fact]
    public void SshKeyService_GeneratesRsaAndEcdsaKeysWithValidFingerprint()
    {
        var ecdsa = SshKeyService.GenerateKeyPair("ECDSA", 256, comment: "test@pc");
        ecdsa.PrivateKeyPem.Should().Contain("BEGIN PRIVATE KEY");
        ecdsa.PublicKeyOpenSsh.Should().StartWith("ecdsa-sha2-nistp256 ");
        ecdsa.Sha256Fingerprint.Should().StartWith("SHA256:");
        SshKeyService.ComputeSha256Fingerprint(ecdsa.PublicKeyOpenSsh).Should().Be(ecdsa.Sha256Fingerprint);

        var rsa = SshKeyService.GenerateKeyPair("RSA", 2048, passphrase: "secret", comment: "rsa@pc");
        rsa.PrivateKeyPem.Should().Contain("BEGIN ENCRYPTED PRIVATE KEY");
        rsa.PublicKeyOpenSsh.Should().StartWith("ssh-rsa ");
    }

    [Fact]
    public async Task CloudSyncService_PushAndPull_RoundTripsEncryptedBundle()
    {
        var dbInit = new DatabaseInitializer(_env);
        await dbInit.InitializeAsync();
        var repo = new SqliteConnectionRepository(_env);

        var group = new ConnectionGroup { Name = "Synced Group" };
        await repo.SaveGroupAsync(group);
        var conn = new ConnectionInfo
        {
            GroupId = group.Id,
            Name = "Synced SSH",
            Hostname = "10.1.2.3",
            Protocol = ProtocolType.SSH
        };
        await repo.SaveConnectionAsync(conn);

        var svc = new ConnectionExportImportService(repo, _env);
        var sync = new CloudSyncService(_env, svc, svc);
        string syncDir = Path.Combine(_tempDir, "cloud");

        string bundlePath = await sync.PushAsync(syncDir, "SyncPass123!");
        File.Exists(bundlePath).Should().BeTrue();

        await repo.DeleteConnectionAsync(conn.Id);
        var pullResult = await sync.PullAsync(syncDir, "SyncPass123!", ConflictResolution.Overwrite);
        (pullResult.ImportedCount + pullResult.OverwrittenCount).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void PluginLoader_InitializesPluginsDirectory()
    {
        var loader = new PluginLoader(_env);
        loader.DiscoverAndLoad();

        Directory.Exists(loader.PluginsDirectory).Should().BeTrue();
        loader.LoadErrors.Should().BeEmpty();
    }

    [Fact]
    public void QuickConnectParser_SerialScheme_AutoDetectsSerial()
    {
        QuickConnectParser.TryParse("serial://COM3", ProtocolType.SSH, out var target)
            .Should().BeTrue();
        target!.Protocol.Should().Be(ProtocolType.Serial);
        target.Hostname.Should().Be("COM3");
        target.ProtocolAutoDetected.Should().BeTrue();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    private sealed class TestAppEnvironment : IAppEnvironment
    {
        public TestAppEnvironment(string root)
        {
            DataDirectory = root;
            LogDirectory = Path.Combine(root, "logs");
            DatabasePath = Path.Combine(root, "connections.db");
            DpapiKeyPath = Path.Combine(root, "dpapi.key");
        }

        public bool IsPortable => true;
        public string DataDirectory { get; }
        public string LogDirectory { get; }
        public string DatabasePath { get; }
        public string DpapiKeyPath { get; }
    }
}
