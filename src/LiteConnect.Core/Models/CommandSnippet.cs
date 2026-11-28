namespace LiteConnect.Core.Models;

/// <summary>
/// Saved reusable shell command snippet for quick execution in SSH terminals
/// or Multi-Execution broadcast (Phase 2).
/// </summary>
public sealed class CommandSnippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string Command { get; set; } = string.Empty;
    public bool AppendNewline { get; set; } = true;
}
