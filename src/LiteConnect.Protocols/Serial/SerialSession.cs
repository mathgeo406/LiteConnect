using System.IO.Ports;
using System.Text;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Models;
using LiteConnect.Terminal;

namespace LiteConnect.Protocols.Serial;

/// <summary>
/// Implements <see cref="IProtocolSession"/> for Serial COM port connections
/// rendered via <see cref="TerminalControl"/> (Phase 4).
/// </summary>
public sealed class SerialSession : IProtocolSession
{
    private readonly TerminalControl _terminalControl;
    private ConnectionInfo? _connectionInfo;
    private SerialPort? _serialPort;
    private bool _disposed;

    public Guid SessionId { get; } = Guid.NewGuid();
    public string DisplayName { get; private set; } = "Serial Session";
    public SessionState State { get; private set; } = SessionState.Idle;
    public ProtocolType Protocol => ProtocolType.Serial;

    public bool CanReconnect =>
        _connectionInfo is not null &&
        State is SessionState.Disconnected or SessionState.Error;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;
    public event EventHandler<SessionNotificationEventArgs>? NotificationRaised;

    public TerminalControl Terminal => _terminalControl;

    public SerialSession()
    {
        _terminalControl = new TerminalControl();
        _terminalControl.InputReceived += OnTerminalInputReceived;
    }

    public static string[] GetAvailablePortNames()
    {
        try { return SerialPort.GetPortNames(); }
        catch { return []; }
    }

    public object GetSessionControl() => _terminalControl;

    public Task ConnectAsync(ConnectionInfo connectionInfo, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(connectionInfo);

        if (State is SessionState.Connecting or SessionState.Connected)
            throw new InvalidOperationException("Serial session is already connecting or connected.");

        _connectionInfo = connectionInfo;
        var s = connectionInfo.SerialSettings ?? new SerialConnectionSettings();

        string portName = !string.IsNullOrWhiteSpace(s.PortName)
            ? s.PortName.Trim()
            : connectionInfo.Hostname.Trim();

        DisplayName = string.IsNullOrWhiteSpace(connectionInfo.Name)
            ? portName
            : connectionInfo.Name;

        SetState(SessionState.Connecting);
        CleanupPort();

        try
        {
            int baud = s.BaudRate is > 0 ? s.BaudRate.Value : 9600;
            int dataBits = s.DataBits is >= 5 and <= 8 ? s.DataBits.Value : 8;
            var parity = Enum.TryParse<Parity>(s.Parity, true, out var p) ? p : Parity.None;
            var stopBits = Enum.TryParse<StopBits>(s.StopBits, true, out var sb) ? sb : StopBits.One;
            var handshake = Enum.TryParse<Handshake>(s.Handshake, true, out var hs) ? hs : Handshake.None;

            _terminalControl.FeedText($"\x1b[90mOpening serial port {portName} ({baud} {dataBits}{parity.ToString()[0]}{(int)stopBits})...\x1b[0m\r\n");

            _serialPort = new SerialPort(portName, baud, parity, dataBits, stopBits)
            {
                Handshake = handshake,
                Encoding = Encoding.UTF8,
                ReadTimeout = 500,
                WriteTimeout = 1000
            };
            _serialPort.DataReceived += OnSerialDataReceived;
            _serialPort.Open();

            SetState(SessionState.Connected);
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _terminalControl.FeedText($"\r\n\x1b[91mSerial port error: {ex.Message}\x1b[0m\r\n");
            RaiseNotification($"Serial connection failed: {ex.Message}", NotificationSeverity.Error);
            CleanupPort();
            SetState(SessionState.Error);
            throw;
        }
    }

    public Task DisconnectAsync()
    {
        if (State is SessionState.Disconnected or SessionState.Idle)
            return Task.CompletedTask;

        SetState(SessionState.Disconnecting);
        CleanupPort();
        SetState(SessionState.Disconnected);
        _terminalControl.FeedText("\r\n\x1b[90m[Serial port closed]\x1b[0m\r\n");
        return Task.CompletedTask;
    }

    public void OnResize(int width, int height) { }

    private void OnSerialDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        var port = _serialPort;
        if (_disposed || port is not { IsOpen: true })
            return;

        try
        {
            int available = port.BytesToRead;
            if (available <= 0) return;
            byte[] buf = new byte[available];
            int read = port.Read(buf, 0, available);
            if (read > 0)
                _terminalControl.FeedBytes(buf.AsSpan(0, read));
        }
        catch { }
    }

    private void OnTerminalInputReceived(object? sender, byte[] data)
    {
        if (_disposed || State != SessionState.Connected || _serialPort is not { IsOpen: true } || data.Length == 0)
            return;

        try
        {
            _serialPort.Write(data, 0, data.Length);
        }
        catch { }
    }

    private void CleanupPort()
    {
        if (_serialPort is not null)
        {
            _serialPort.DataReceived -= OnSerialDataReceived;
            try { if (_serialPort.IsOpen) _serialPort.Close(); } catch { }
            try { _serialPort.Dispose(); } catch { }
            _serialPort = null;
        }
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
        CleanupPort();
    }
}
