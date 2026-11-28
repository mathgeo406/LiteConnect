namespace LiteConnect.Core.Abstractions;

/// <summary>
/// Extensibility contract for external protocol plugins loaded from the <c>plugins/</c> directory (Phase 4).
/// </summary>
public interface IProtocolPlugin
{
    string Id { get; }
    string Name { get; }
    string ProtocolDisplayName { get; }
    int DefaultPort { get; }
    IProtocolSession CreateSession();
}
