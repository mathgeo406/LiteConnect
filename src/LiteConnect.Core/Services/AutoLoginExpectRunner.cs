namespace LiteConnect.Core.Services;

/// <summary>
/// Parses and steps through Expect-style auto-login scripts (Phase 3).
/// Supported directives (one per line):
/// <list type="bullet">
///   <item><c>expect: &lt;substring&gt;</c> — waits for the remote output to contain &lt;substring&gt;</item>
///   <item><c>send: &lt;text&gt;</c> — sends &lt;text&gt; followed by CR (<c>\r</c>); supports <c>{username}</c> and <c>{password}</c></item>
///   <item><c>wait: &lt;ms&gt;</c> — pauses for &lt;ms&gt; milliseconds before continuing</item>
/// </list>
/// </summary>
public sealed class AutoLoginExpectRunner
{
    public sealed record ExpectStep(string Action, string Value);

    private readonly List<ExpectStep> _steps;
    private int _index;
    private string _buffer = string.Empty;

    public bool IsCompleted => _index >= _steps.Count;

    public AutoLoginExpectRunner(string? script)
    {
        _steps = Parse(script);
    }

    public static List<ExpectStep> Parse(string? script)
    {
        var list = new List<ExpectStep>();
        if (string.IsNullOrWhiteSpace(script))
            return list;

        foreach (var rawLine in script.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int colonIdx = line.IndexOf(':');
            if (colonIdx <= 0)
            {
                list.Add(new ExpectStep("send", line));
                continue;
            }

            string action = line[..colonIdx].Trim().ToLowerInvariant();
            string value  = line[(colonIdx + 1)..].TrimStart();
            list.Add(new ExpectStep(action, value));
        }

        return list;
    }

    public async Task ProcessOutputAsync(
        string chunk,
        string? username,
        string? password,
        Func<string, Task> sendAsync,
        CancellationToken ct = default)
    {
        if (IsCompleted)
            return;

        if (!string.IsNullOrEmpty(chunk))
        {
            _buffer += chunk;
            if (_buffer.Length > 4096)
                _buffer = _buffer[^2048..];
        }

        while (_index < _steps.Count && !ct.IsCancellationRequested)
        {
            var step = _steps[_index];
            switch (step.Action)
            {
                case "expect":
                    if (!_buffer.Contains(step.Value, StringComparison.OrdinalIgnoreCase))
                        return; // Wait for more output
                    _buffer = string.Empty;
                    _index++;
                    break;

                case "wait":
                    if (int.TryParse(step.Value, out int ms) && ms > 0)
                        await Task.Delay(Math.Min(ms, 30_000), ct);
                    _index++;
                    break;

                case "send":
                    string expanded = step.Value
                        .Replace("{username}", username ?? string.Empty, StringComparison.Ordinal)
                        .Replace("{password}", password ?? string.Empty, StringComparison.Ordinal);
                    await sendAsync(expanded + "\r");
                    _index++;
                    break;

                default:
                    _index++;
                    break;
            }
        }
    }
}
