using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace LiteConnect.Core.Services;

/// <summary>
/// Builds and broadcasts IEEE 802.3 Wake-on-LAN (WOL) magic packets over UDP (Phase 4).
/// </summary>
public static class WakeOnLanService
{
    public static byte[] ParseMacAddress(string macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
            throw new ArgumentException("MAC address cannot be empty.", nameof(macAddress));

        string hex = new string(macAddress.Where(c => Uri.IsHexDigit(c)).ToArray());
        if (hex.Length != 12)
            throw new FormatException($"Invalid MAC address '{macAddress}'. Expected 12 hex digits.");

        byte[] mac = new byte[6];
        for (int i = 0; i < 6; i++)
        {
            mac[i] = byte.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        return mac;
    }

    public static byte[] BuildMagicPacket(byte[] macBytes)
    {
        ArgumentNullException.ThrowIfNull(macBytes);
        if (macBytes.Length != 6)
            throw new ArgumentException("MAC address must be 6 bytes.", nameof(macBytes));

        byte[] packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++)
            packet[i] = 0xFF;

        for (int rep = 0; rep < 16; rep++)
            Buffer.BlockCopy(macBytes, 0, packet, 6 + rep * 6, 6);

        return packet;
    }

    public static async Task SendMagicPacketAsync(
        string macAddress,
        string broadcastIp = "255.255.255.255",
        int port = 9,
        CancellationToken ct = default)
    {
        byte[] macBytes = ParseMacAddress(macAddress);
        byte[] packet = BuildMagicPacket(macBytes);

        if (!IPAddress.TryParse(broadcastIp, out var ip))
            ip = IPAddress.Broadcast;

        using var udp = new UdpClient { EnableBroadcast = true };
        var endpoint = new IPEndPoint(ip, port is > 0 and <= 65535 ? port : 9);
        await udp.SendAsync(packet, endpoint, ct);
    }
}
