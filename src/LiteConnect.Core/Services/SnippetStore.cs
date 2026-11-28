using System.Text.Json;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Models;

namespace LiteConnect.Core.Services;

/// <summary>
/// Persists user-defined <see cref="CommandSnippet"/> entries to <c>snippets.json</c>
/// in <see cref="IAppEnvironment.DataDirectory"/>.
/// </summary>
public sealed class SnippetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public SnippetStore(IAppEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _filePath = Path.Combine(environment.DataDirectory, "snippets.json");
    }

    public List<CommandSnippet> Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                string json = File.ReadAllText(_filePath);
                var items = JsonSerializer.Deserialize<List<CommandSnippet>>(json, JsonOptions);
                if (items is not null)
                    return items;
            }
        }
        catch
        {
            // Fall back to defaults if file is unreadable
        }

        var defaults = CreateDefaultSnippets();
        Save(defaults);
        return defaults;
    }

    public void Save(IEnumerable<CommandSnippet> snippets)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(snippets.ToList(), JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch
        {
            // Best-effort persistence
        }
    }

    private static List<CommandSnippet> CreateDefaultSnippets() =>
    [
        new CommandSnippet
        {
            Name = "System Uptime & Load",
            Category = "System",
            Command = "uptime"
        },
        new CommandSnippet
        {
            Name = "Disk Usage",
            Category = "System",
            Command = "df -h"
        },
        new CommandSnippet
        {
            Name = "Memory Usage",
            Category = "System",
            Command = "free -h"
        },
        new CommandSnippet
        {
            Name = "Listening Ports",
            Category = "Network",
            Command = "ss -tulnp"
        }
    ];
}
