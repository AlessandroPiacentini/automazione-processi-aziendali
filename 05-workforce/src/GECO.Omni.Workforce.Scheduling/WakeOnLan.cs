using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace GECO.Omni.Workforce.Scheduling;

/// <summary>Invia un pacchetto Wake-on-LAN (<see cref="UdpWakeSender"/>, o un finto nei test).</summary>
public interface IWakeSender
{
    /// <summary>Invia il pacchetto magico per il MAC all'indirizzo di broadcast (default: broadcast generale). <paramref name="viaNodeId"/> è il nodo, sulla stessa LAN del bersaglio, che lo invia.</summary>
    ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default);
}

/// <summary>Il pacchetto magico del Wake-on-LAN.</summary>
public static class MagicPacket
{
    /// <summary>6 byte <c>FF</c> seguiti da 16 volte il MAC (102 byte). Il MAC è <c>AA:BB:CC:DD:EE:FF</c>.</summary>
    /// <exception cref="ArgumentException">MAC malformato.</exception>
    public static byte[] Build(string mac)
    {
        ArgumentNullException.ThrowIfNull(mac);
        var parts = mac.Split(':');
        if (parts.Length != 6 || parts.Any(p => p.Length != 2 || !byte.TryParse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)))
            throw new ArgumentException($"MAC non valido: '{mac}' (atteso AA:BB:CC:DD:EE:FF).", nameof(mac));

        var bytes = parts.Select(p => byte.Parse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        var packet = new byte[6 + 16 * 6];
        Array.Fill(packet, (byte)0xFF, 0, 6);
        for (var i = 0; i < 16; i++)
            Array.Copy(bytes, 0, packet, 6 + i * 6, 6);
        return packet;
    }
}

/// <summary>Invia il pacchetto magico in UDP broadcast sulla porta 9. Un MAC tutto zero o tutto <c>FF</c> è un segnaposto, non un nodo: non si invia nulla.</summary>
public sealed class UdpWakeSender(int port = 9) : IWakeSender
{

    /// <inheritdoc />
    public async ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default)
    {
        var packet = MagicPacket.Build(mac);
        if (packet.AsSpan(6, 6).ToArray().All(b => b == 0) || packet.AsSpan(6, 6).ToArray().All(b => b == 0xFF))
            throw new InvalidOperationException("MAC segnaposto: il manifest del nodo non ha un indirizzo vero.");
        var target = broadcast is null ? IPAddress.Broadcast : IPAddress.Parse(broadcast);

        using var client = new UdpClient { EnableBroadcast = true };
        await client.SendAsync(packet, new IPEndPoint(target, port), ct).ConfigureAwait(false);
    }
}
