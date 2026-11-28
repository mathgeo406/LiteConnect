using System.Net.Sockets;
using System.Text;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Models;
using LiteConnect.Core.Services;
using LiteConnect.Terminal;

using CoreProtocolType = LiteConnect.Core.Models.ProtocolType;

namespace LiteConnect.Protocols.Telnet;

/// <summary>
/// Implements <see cref="IProtocolSession"/> for raw TCP / Telnet connections (RFC 854)
/// rendered via <see cref="TerminalControl"/>. Supports Telnet IAC negotiation
/// (Suppress Go Ahead, Echo, Terminal Type, and NAWS window size updates).
/// </summary>
public sealed class TelnetSession : IProtocolSession
{
    // Telnet protocol bytes (RFC 854 / 855 / 1073 / 1091)
    private const byte IAC  = 255;
    private const byte DONT = 254;
    private const byte DO   = 253;
    private const byte WONT = 252;
    private const byte WILL = 251;
    private const byte SB   = 250;
    private const byte SE   = 240;

    private const byte OPT_ECHO  = 1;
    private const byte OPT_SGA   = 3;
    private const byte OPT_TTYPE = 24;
    private const byte OPT_NAWS  = 31;

    private readonly TerminalControl _terminalControl;
    private ConnectionInfo? _connectionInfo;
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private bool _nawsNegotiated;
    private bool _userInitiatedDisconnect;
    private bool _disposed;

    public Guid SessionId { get; } = Guid.NewGuid();
    public string DisplayName { get; private set; } = "Telnet Session";
    public SessionState State { get; private set; } = SessionState.Idle;
    public CoreProtocolType Protocol => CoreProtocolType.Telnet;

    public bool CanReconnect =>
        _connectionInfo is not null &&
        State is SessionState.Disconnected or SessionState.Error;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;
    public event EventHandler<SessionNotificationEventArgs>? NotificationRaised;

    public TerminalControl Terminal => _terminalControl;

    public TelnetSession()
    {
        _terminalControl = new TerminalControl();
        _terminalControl.InputReceived   += OnTerminalInputReceived;
        _terminalControl.TerminalResized += OnTerminalResized;
        _terminalControl.TitleChanged    += (_, title) =>
        {
            if (!string.IsNullOrWhiteSpace(title))
                DisplayName = title;
        };
    }

    public object GetSessionControl() => _terminalControl;

    public async Task ConnectAsync(ConnectionInfo connectionInfo, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(connectionInfo);

        if (State is SessionState.Connecting or SessionState.Connected)
            throw new InvalidOperationException("Telnet session is already connecting or connected.");

        _connectionInfo = connectionInfo;
        _userInitiatedDisconnect = false;
        _nawsNegotiated = false;
        DisplayName = string.IsNullOrWhiteSpace(connectionInfo.Name)
            ? connectionInfo.Hostname
            : connectionInfo.Name;

        SetState(SessionState.Connecting);
        CleanupConnection();

        try
        {
            string host = connectionInfo.Hostname.Trim();
            int port = connectionInfo.EffectivePort > 0 ? connectionInfo.EffectivePort : 23;

            _terminalControl.FeedText($"\x1b[90mConnecting via Telnet to {host}:{port}...\x1b[0m\r\n");

            _tcpClient = new TcpClient { NoDelay = true };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

            await _tcpClient.ConnectAsync(host, port, timeoutCts.Token);
            _stream = _tcpClient.GetStream();

            SetState(SessionState.Connected);

            _readCts = new CancellationTokenSource();
            _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _terminalControl.FeedText($"\r\n\x1b[91mTelnet connection failed: {ex.Message}\x1b[0m\r\n");
            RaiseNotification($"Telnet connection failed: {ex.Message}", NotificationSeverity.Error);
            CleanupConnection();
            SetState(SessionState.Error);
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        if (State is SessionState.Disconnected or SessionState.Idle)
            return;

        _userInitiatedDisconnect = true;
        SetState(SessionState.Disconnecting);

        try
        {
            _readCts?.Cancel();
            if (_readTask is not null)
                await _readTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch { }
        finally
        {
            CleanupConnection();
            SetState(SessionState.Disconnected);
            _terminalControl.FeedText("\r\n\x1b[90m[Telnet disconnected]\x1b[0m\r\n");
        }
    }

    public void OnResize(int width, int height)
    {
        // TerminalControl handles pixel-to-cell resize and raises TerminalResized
    }

    public async Task SendTextAsync(string text, CancellationToken ct = default)
    {
        if (_disposed || State != SessionState.Connected || _stream is null || string.IsNullOrEmpty(text))
            return;

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await _stream.WriteAsync(bytes, ct);
        await _stream.FlushAsync(ct);
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        var plainBytes = new List<byte>(4096);
        var expectRunner = new AutoLoginExpectRunner(_connectionInfo?.SshSettings?.ExpectScript);

        try
        {
            while (!ct.IsCancellationRequested && _stream is not null)
            {
                int read = await _stream.ReadAsync(buffer, ct);
                if (read == 0)
                    break;

                plainBytes.Clear();
                ProcessTelnetBytes(buffer.AsSpan(0, read), plainBytes);

                if (plainBytes.Count > 0)
                {
                    byte[] arr = plainBytes.ToArray();
                    _terminalControl.FeedBytes(arr);

                    if (!expectRunner.IsCompleted)
                    {
                        string chunk = Encoding.UTF8.GetString(arr);
                        await expectRunner.ProcessOutputAsync(
                            chunk,
                            _connectionInfo?.Username,
                            _connectionInfo?.Password,
                            text => SendTextAsync(text, ct),
                            ct);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal disconnect
        }
        catch (Exception ex)
        {
            if (!_userInitiatedDisconnect && !_disposed)
            {
                _terminalControl.FeedText($"\r\n\x1b[91mConnection lost: {ex.Message}\x1b[0m\r\n");
                RaiseNotification($"Telnet connection lost: {ex.Message}", NotificationSeverity.Warning);
            }
        }
        finally
        {
            if (!_disposed && State != SessionState.Disconnected)
            {
                CleanupConnection();
                SetState(SessionState.Disconnected);
            }
        }
    }

    private void ProcessTelnetBytes(ReadOnlySpan<byte> input, List<byte> output)
    {
        int i = 0;
        while (i < input.Length)
        {
            byte b = input[i];
            if (b != IAC)
            {
                output.Add(b);
                i++;
                continue;
            }

            if (i + 1 >= input.Length)
                break;

            byte cmd = input[i + 1];
            if (cmd == IAC)
            {
                // Escaped 0xFF data byte
                output.Add(IAC);
                i += 2;
                continue;
            }

            if (cmd is WILL or WONT or DO or DONT)
            {
                if (i + 2 >= input.Length)
                    break;

                byte opt = input[i + 2];
                HandleOptionNegotiation(cmd, opt);
                i += 3;
                continue;
            }

            if (cmd == SB)
            {
                int endIdx = -1;
                for (int j = i + 2; j + 1 < input.Length; j++)
                {
                    if (input[j] == IAC && input[j + 1] == SE)
                    {
                        endIdx = j;
                        break;
                    }
                }

                if (endIdx < 0)
                    break;

                HandleSubnegotiation(input[(i + 2)..endIdx]);
                i = endIdx + 2;
                continue;
            }

            i += 2;
        }
    }

    private void HandleOptionNegotiation(byte cmd, byte opt)
    {
        if (_stream is null)
            return;

        try
        {
            switch (cmd)
            {
                case DO:
                    if (opt is OPT_TTYPE or OPT_NAWS or OPT_SGA)
                    {
                        _stream.Write([IAC, WILL, opt]);
                        if (opt == OPT_NAWS)
                        {
                            _nawsNegotiated = true;
                            SendNaws(_terminalControl.Buffer.Columns, _terminalControl.Buffer.Rows);
                        }
                    }
                    else
                    {
                        _stream.Write([IAC, WONT, opt]);
                    }
                    break;

                case WILL:
                    if (opt is OPT_ECHO or OPT_SGA)
                        _stream.Write([IAC, DO, opt]);
                    else
                        _stream.Write([IAC, DONT, opt]);
                    break;
            }
            _stream.Flush();
        }
        catch { }
    }

    private void HandleSubnegotiation(ReadOnlySpan<byte> payload)
    {
        if (_stream is null || payload.Length < 2)
            return;

        // IAC SB TTYPE SEND (1) IAC SE -> IAC SB TTYPE IS (0) "xterm-256color" IAC SE
        if (payload[0] == OPT_TTYPE && payload[1] == 1)
        {
            try
            {
                byte[] termBytes = Encoding.ASCII.GetBytes("xterm-256color");
                byte[] resp = new byte[4 + termBytes.Length + 2];
                resp[0] = IAC;
                resp[1] = SB;
                resp[2] = OPT_TTYPE;
                resp[3] = 0; // IS
                termBytes.CopyTo(resp, 4);
                resp[^2] = IAC;
                resp[^1] = SE;
                _stream.Write(resp);
                _stream.Flush();
            }
            catch { }
        }
    }

    private void SendNaws(int cols, int rows)
    {
        if (!_nawsNegotiated || _stream is null || State != SessionState.Connected)
            return;

        try
        {
            ushort c = (ushort)Math.Clamp(cols, 10, 500);
            ushort r = (ushort)Math.Clamp(rows, 4, 200);
            _stream.Write([IAC, SB, OPT_NAWS, (byte)(c >> 8), (byte)(c & 0xFF), (byte)(r >> 8), (byte)(r & 0xFF), IAC, SE]);
            _stream.Flush();
        }
        catch { }
    }

    private void OnTerminalInputReceived(object? sender, byte[] data)
    {
        if (_disposed || State != SessionState.Connected || _stream is null || data.Length == 0)
            return;

        try
        {
            _stream.Write(data, 0, data.Length);
            _stream.Flush();
        }
        catch { }
    }

    private void OnTerminalResized(object? sender, TerminalResizeEventArgs e)
        => SendNaws(e.Columns, e.Rows);

    private void CleanupConnection()
    {
        try { _stream?.Dispose(); } catch { }
        _stream = null;
        try { _tcpClient?.Close(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        _tcpClient = null;
    }

    private void SetState(SessionState next)
    {
        if (State == next) return;
        var prev = State;
        State = next;
        StateChanged?.Invoke(this, new SessionStateChangedEventArgs(prev, next));
    }

    private void RaiseNotification(string message, NotificationSeverity severity)
        => NotificationRaised?.Invoke(this, new SessionNotificationEventArgs(message, severity));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _userInitiatedDisconnect = true;
        try { _readCts?.Cancel(); } catch { }
        try { _readCts?.Dispose(); } catch { }
        CleanupConnection();
    }
}
