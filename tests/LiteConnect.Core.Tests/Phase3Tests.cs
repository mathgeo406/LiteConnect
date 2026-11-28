using FluentAssertions;
using LiteConnect.Core.Models;
using LiteConnect.Core.Services;

namespace LiteConnect.Core.Tests;

public sealed class Phase3Tests
{
    [Fact]
    public void ConnectionInfo_EffectivePort_TelnetDefaultsTo23()
    {
        var info = new ConnectionInfo
        {
            Hostname = "router.local",
            Protocol = ProtocolType.Telnet
        };

        info.EffectivePort.Should().Be(23);
    }

    [Fact]
    public void QuickConnectParser_TelnetSchemeAndPort23_AutoDetectsTelnet()
    {
        QuickConnectParser.TryParse("telnet://switch.local:2323", ProtocolType.SSH, out var byScheme)
            .Should().BeTrue();
        byScheme!.Protocol.Should().Be(ProtocolType.Telnet);
        byScheme.Port.Should().Be(2323);
        byScheme.ProtocolAutoDetected.Should().BeTrue();

        QuickConnectParser.TryParse("10.0.0.1:23", ProtocolType.SSH, out var byPort)
            .Should().BeTrue();
        byPort!.Protocol.Should().Be(ProtocolType.Telnet);
        byPort.Port.Should().Be(23);
    }

    [Fact]
    public async Task AutoLoginExpectRunner_ProcessesExpectAndSendSteps()
    {
        var script = """
            # Router auto-login
            expect: Username:
            send: {username}
            expect: Password:
            send: {password}
            send: enable
            """;

        var runner = new AutoLoginExpectRunner(script);
        var sent = new List<string>();

        await runner.ProcessOutputAsync("Welcome\r\nUsername: ", "admin", "s3cr3t", s =>
        {
            sent.Add(s);
            return Task.CompletedTask;
        });

        sent.Should().Equal("admin\r");
        runner.IsCompleted.Should().BeFalse();

        await runner.ProcessOutputAsync("Password: ", "admin", "s3cr3t", s =>
        {
            sent.Add(s);
            return Task.CompletedTask;
        });

        sent.Should().Equal("admin\r", "s3cr3t\r", "enable\r");
        runner.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void WindowsCredentialManager_SaveReadDelete_RoundTripsOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string target = WindowsCredentialManager.BuildTargetName(Guid.NewGuid());
        try
        {
            WindowsCredentialManager.Save(target, "testuser", "P@ssw0rd!").Should().BeTrue();
            var read = WindowsCredentialManager.Read(target);
            read.Should().NotBeNull();
            read!.Value.Username.Should().Be("testuser");
            read.Value.Password.Should().Be("P@ssw0rd!");
        }
        finally
        {
            WindowsCredentialManager.Delete(target);
        }
    }
}
