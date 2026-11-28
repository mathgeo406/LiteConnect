using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteConnect.Core.Abstractions;
using LiteConnect.Core.Models;
using MarcusW.VncClient;
using MarcusW.VncClient.Output;
using MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing;
using MarcusW.VncClient.Protocol.SecurityTypes;
using MarcusW.VncClient.Rendering;
using MarcusW.VncClient.Security;
using Microsoft.Extensions.Logging.Abstractions;
using MediaColor = System.Windows.Media.Color;
using VncMouseButtons = MarcusW.VncClient.MouseButtons;
using WpfImage = System.Windows.Controls.Image;
using WpfKey = System.Windows.Input.Key;
using WpfPoint = System.Windows.Point;
using VncSize = MarcusW.VncClient.Size;
using VncPosition = MarcusW.VncClient.Position;
using VncScreen = MarcusW.VncClient.Screen;

namespace LiteConnect.Protocols.Vnc;

/// <summary>
/// Implements <see cref="IProtocolSession"/> for VNC connections using <c>MarcusW.VncClient</c>
/// and renders the remote framebuffer directly to a WPF <see cref="WriteableBitmap"/>.
/// </summary>
public sealed class VncSession :
    IProtocolSession,
    IRenderTarget,
    IAuthenticationHandler,
    IOutputHandler
{
    private readonly Border _container;
    private readonly WpfImage _image;
    private WriteableBitmap? _bitmap;
    private ConnectionInfo? _connectionInfo;
    private RfbConnection? _rfbConnection;
    private bool _viewOnly;
    private bool _disposed;

    public Guid SessionId { get; } = Guid.NewGuid();
    public string DisplayName { get; private set; } = "VNC Session";
    public SessionState State { get; private set; } = SessionState.Idle;
    public ProtocolType Protocol => ProtocolType.VNC;

    public bool CanReconnect =>
        _connectionInfo is not null &&
        State is SessionState.Disconnected or SessionState.Error;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;
    public event EventHandler<SessionNotificationEventArgs>? NotificationRaised;

    public VncSession()
    {
        _image = new WpfImage
        {
            Stretch = Stretch.Uniform,
            Focusable = true
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        _image.MouseMove += OnImageMouseMove;
        _image.MouseDown += OnImageMouseDown;
        _image.MouseUp += OnImageMouseUp;
        _image.MouseWheel += OnImageMouseWheel;
        _image.KeyDown += OnImageKeyDown;
        _image.KeyUp += OnImageKeyUp;

        _container = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromRgb(0x1E, 0x1E, 0x1E)),
            Child = _image,
            Focusable = true
        };
        _container.MouseDown += (_, _) => _image.Focus();
    }

    public object GetSessionControl() => _container;

    public async Task ConnectAsync(ConnectionInfo connectionInfo, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(connectionInfo);

        if (State is SessionState.Connecting or SessionState.Connected)
            throw new InvalidOperationException("VNC session is already connecting or connected.");

        _connectionInfo = connectionInfo;
        _viewOnly = connectionInfo.VncSettings?.ViewOnly ?? false;
        DisplayName = string.IsNullOrWhiteSpace(connectionInfo.Name)
            ? connectionInfo.Hostname
            : connectionInfo.Name;

        SetState(SessionState.Connecting);
        await CleanupConnectionAsync();

        try
        {
            var client = new VncClient(NullLoggerFactory.Instance);
            var parameters = new ConnectParameters
            {
                TransportParameters = new MarcusW.VncClient.Protocol.Implementation.Services.Transports.TcpTransportParameters
                {
                    Host = connectionInfo.Hostname.Trim(),
                    Port = connectionInfo.EffectivePort > 0 ? connectionInfo.EffectivePort : 5900
                },
                AuthenticationHandler = this,
                InitialRenderTarget = this,
                InitialOutputHandler = this,
                ConnectTimeout = TimeSpan.FromSeconds(15),
                AllowSharedConnection = true,
                JpegQualityLevel = 6
            };

            _rfbConnection = await client.ConnectAsync(parameters, ct);
            _rfbConnection.PropertyChanged += OnRfbConnectionPropertyChanged;

            if (!string.IsNullOrWhiteSpace(_rfbConnection.DesktopName))
                DisplayName = _rfbConnection.DesktopName;

            SetState(SessionState.Connected);
        }
        catch (Exception ex)
        {
            RaiseNotification($"VNC connection failed: {ex.Message}", NotificationSeverity.Error);
            await CleanupConnectionAsync();
            SetState(SessionState.Error);
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        if (State is SessionState.Disconnected or SessionState.Idle)
            return;

        SetState(SessionState.Disconnecting);
        await CleanupConnectionAsync();
        SetState(SessionState.Disconnected);
    }

    public void OnResize(int width, int height)
    {
        // WriteableBitmap scales uniformly inside the WPF Image control
    }

    public void SetStretchMode(bool fitToTab)
    {
        _image.Dispatcher.Invoke(() =>
            _image.Stretch = fitToTab ? Stretch.Uniform : Stretch.None);
    }

    public void SendCtrlAltDel()
    {
        if (_viewOnly || _rfbConnection is null || State != SessionState.Connected)
            return;

        const KeySymbol ctrlLeft = (KeySymbol)0xFFE3;
        const KeySymbol altLeft  = (KeySymbol)0xFFE9;
        const KeySymbol delete   = (KeySymbol)0xFFFF;

        _rfbConnection.EnqueueMessage(new KeyEventMessage(true, ctrlLeft), CancellationToken.None);
        _rfbConnection.EnqueueMessage(new KeyEventMessage(true, altLeft), CancellationToken.None);
        _rfbConnection.EnqueueMessage(new KeyEventMessage(true, delete), CancellationToken.None);
        _rfbConnection.EnqueueMessage(new KeyEventMessage(false, delete), CancellationToken.None);
        _rfbConnection.EnqueueMessage(new KeyEventMessage(false, altLeft), CancellationToken.None);
        _rfbConnection.EnqueueMessage(new KeyEventMessage(false, ctrlLeft), CancellationToken.None);
    }

    // ── IRenderTarget ───────────────────────────────────────────────────────────

    public IFramebufferReference GrabFramebufferReference(VncSize size, IImmutableSet<VncScreen> layout)
    {
        int width = Math.Max(1, size.Width);
        int height = Math.Max(1, size.Height);

        return _image.Dispatcher.Invoke(() =>
        {
            if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
            {
                _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                _image.Source = _bitmap;
            }

            _bitmap.Lock();
            return new WpfFramebufferReference(_bitmap, size);
        });
    }

    private sealed class WpfFramebufferReference(WriteableBitmap bitmap, VncSize size) : IFramebufferReference
    {
        public IntPtr Address => bitmap.BackBuffer;
        public VncSize Size => size;
        public MarcusW.VncClient.PixelFormat Format => MarcusW.VncClient.PixelFormat.Plain;
        public double HorizontalDpi => 96.0;
        public double VerticalDpi => 96.0;

        public void Dispose()
        {
            bitmap.Dispatcher.Invoke(() =>
            {
                bitmap.AddDirtyRect(new Int32Rect(0, 0, size.Width, size.Height));
                bitmap.Unlock();
            });
        }
    }

    // ── IAuthenticationHandler ──────────────────────────────────────────────────

    public Task<TInput> ProvideAuthenticationInputAsync<TInput>(
        RfbConnection connection,
        ISecurityType securityType,
        IAuthenticationInputRequest<TInput> request)
        where TInput : class, IAuthenticationInput
    {
        string password = _connectionInfo?.Password ?? string.Empty;

        if (typeof(TInput) == typeof(PasswordAuthenticationInput))
            return Task.FromResult((TInput)(object)new PasswordAuthenticationInput(password));

        throw new NotSupportedException($"Unsupported VNC authentication input type: {typeof(TInput).Name}");
    }

    // ── IOutputHandler ──────────────────────────────────────────────────────────

    public void RingBell()
    {
        System.Media.SystemSounds.Beep.Play();
    }

    public void HandleServerClipboardUpdate(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        _image.Dispatcher.BeginInvoke(() =>
        {
            try { System.Windows.Clipboard.SetText(text); } catch { }
        });
    }

    // ── Mouse & Keyboard Input ──────────────────────────────────────────────────

    private void OnImageMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        => SendPointerEvent(e.GetPosition(_image), GetPressedButtons(e));

    private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
    {
        _image.Focus();
        SendPointerEvent(e.GetPosition(_image), GetPressedButtons(e));
    }

    private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
        => SendPointerEvent(e.GetPosition(_image), GetPressedButtons(e));

    private void OnImageMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var buttons = GetPressedButtons(e);
        var pos = e.GetPosition(_image);
        buttons |= e.Delta > 0 ? VncMouseButtons.WheelUp : VncMouseButtons.WheelDown;
        SendPointerEvent(pos, buttons);
        SendPointerEvent(pos, GetPressedButtons(e));
    }

    private void SendPointerEvent(WpfPoint pos, VncMouseButtons buttons)
    {
        if (_viewOnly || _rfbConnection is null || _bitmap is null || State != SessionState.Connected)
            return;

        if (_image.ActualWidth <= 0 || _image.ActualHeight <= 0)
            return;

        int fbX = (int)Math.Clamp(pos.X * _bitmap.PixelWidth / _image.ActualWidth, 0, _bitmap.PixelWidth - 1);
        int fbY = (int)Math.Clamp(pos.Y * _bitmap.PixelHeight / _image.ActualHeight, 0, _bitmap.PixelHeight - 1);

        _rfbConnection.EnqueueMessage(
            new PointerEventMessage(new VncPosition(fbX, fbY), buttons),
            CancellationToken.None);
    }

    private static VncMouseButtons GetPressedButtons(System.Windows.Input.MouseEventArgs e)
    {
        VncMouseButtons buttons = VncMouseButtons.None;
        if (e.LeftButton == MouseButtonState.Pressed) buttons |= VncMouseButtons.Left;
        if (e.MiddleButton == MouseButtonState.Pressed) buttons |= VncMouseButtons.Middle;
        if (e.RightButton == MouseButtonState.Pressed) buttons |= VncMouseButtons.Right;
        return buttons;
    }

    private void OnImageKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_viewOnly || _rfbConnection is null || State != SessionState.Connected)
            return;

        var key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
        if (TryMapKeySymbol(key, out var sym))
        {
            _rfbConnection.EnqueueMessage(new KeyEventMessage(true, sym), CancellationToken.None);
            e.Handled = true;
        }
    }

    private void OnImageKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_viewOnly || _rfbConnection is null || State != SessionState.Connected)
            return;

        var key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
        if (TryMapKeySymbol(key, out var sym))
        {
            _rfbConnection.EnqueueMessage(new KeyEventMessage(false, sym), CancellationToken.None);
            e.Handled = true;
        }
    }

    private static bool TryMapKeySymbol(WpfKey key, out KeySymbol symbol)
    {
        symbol = key switch
        {
            WpfKey.Back       => (KeySymbol)0xFF08,
            WpfKey.Tab        => (KeySymbol)0xFF09,
            WpfKey.Return     => (KeySymbol)0xFF0D,
            WpfKey.Escape     => (KeySymbol)0xFF1B,
            WpfKey.Insert     => (KeySymbol)0xFF63,
            WpfKey.Delete     => (KeySymbol)0xFFFF,
            WpfKey.Home       => (KeySymbol)0xFF50,
            WpfKey.End        => (KeySymbol)0xFF57,
            WpfKey.PageUp     => (KeySymbol)0xFF55,
            WpfKey.PageDown   => (KeySymbol)0xFF56,
            WpfKey.Left       => (KeySymbol)0xFF51,
            WpfKey.Up         => (KeySymbol)0xFF52,
            WpfKey.Right      => (KeySymbol)0xFF53,
            WpfKey.Down       => (KeySymbol)0xFF54,
            WpfKey.LeftShift  => (KeySymbol)0xFFE1,
            WpfKey.RightShift => (KeySymbol)0xFFE2,
            WpfKey.LeftCtrl   => (KeySymbol)0xFFE3,
            WpfKey.RightCtrl  => (KeySymbol)0xFFE4,
            WpfKey.LeftAlt    => (KeySymbol)0xFFE9,
            WpfKey.RightAlt   => (KeySymbol)0xFFEA,
            WpfKey.Space      => (KeySymbol)0x0020,
            >= WpfKey.F1 and <= WpfKey.F12 => (KeySymbol)(0xFFBE + (key - WpfKey.F1)),
            >= WpfKey.D0 and <= WpfKey.D9 => (KeySymbol)('0' + (key - WpfKey.D0)),
            >= WpfKey.A and <= WpfKey.Z => (KeySymbol)(
                (Keyboard.IsKeyDown(WpfKey.LeftShift) || Keyboard.IsKeyDown(WpfKey.RightShift) || Console.CapsLock)
                    ? ('A' + (key - WpfKey.A))
                    : ('a' + (key - WpfKey.A))),
            _ => default
        };

        return symbol != default;
    }

    private void OnRfbConnectionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RfbConnection.ConnectionState) || _rfbConnection is null)
            return;

        if (_rfbConnection.ConnectionState is ConnectionState.Interrupted or ConnectionState.Closed)
        {
            string msg = _rfbConnection.InterruptionCause?.Message ?? "VNC session disconnected.";
            if (_rfbConnection.InterruptionCause is not null)
                RaiseNotification(msg, NotificationSeverity.Warning);
            SetState(SessionState.Disconnected);
        }
    }

    private async Task CleanupConnectionAsync()
    {
        if (_rfbConnection is not null)
        {
            _rfbConnection.PropertyChanged -= OnRfbConnectionPropertyChanged;
            try { await _rfbConnection.CloseAsync(); } catch { }
            try { _rfbConnection.Dispose(); } catch { }
            _rfbConnection = null;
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
        _ = CleanupConnectionAsync();
    }
}
