using FluentAssertions;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Models;
using LiteConnect.Core.Services;

namespace LiteConnect.Core.Tests;

public sealed class Phase2Tests : IDisposable
{
    private readonly string _tempDir;
    private readonly IAppEnvironment _env;

    public Phase2Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"LiteConnect_P2_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _env = new TestAppEnvironment(_tempDir);
    }

    [Fact]
    public void SnippetStore_FirstLoad_SeedsDefaultsAndPersists()
    {
        var store = new SnippetStore(_env);
        var initial = store.Load();

        initial.Should().NotBeEmpty();
        File.Exists(Path.Combine(_tempDir, "snippets.json")).Should().BeTrue();
    }

    [Fact]
    public void SnippetStore_SaveAndReload_PreservesCustomSnippets()
    {
        var store = new SnippetStore(_env);
        var custom = new List<CommandSnippet>
        {
            new()
            {
                Name = "Tail Nginx Error Log",
                Category = "Web",
                Command = "sudo tail -n 100 /var/log/nginx/error.log",
                AppendNewline = true
            }
        };

        store.Save(custom);
        var reloaded = store.Load();

        reloaded.Should().HaveCount(1);
        reloaded[0].Name.Should().Be("Tail Nginx Error Log");
        reloaded[0].Category.Should().Be("Web");
        reloaded[0].Command.Should().Contain("/var/log/nginx/error.log");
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
