using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// Da dove arriva (o dove va) una connessione, ai fini della fiducia (ADR-015). Tailscale cifra il traffico con WireGuard e dà a ogni dispositivo un indirizzo nell'intervallo
/// <c>100.64.0.0/10</c> (IPv4) o <c>fd7a:115c:a1e0::/48</c> (IPv6): dentro quell'intervallo <c>http</c> non viaggia in chiaro. Fuori da loopback e da quell'intervallo non si fida nulla.
/// </summary>
public static class TailnetAddress
{
    /// <summary>Vero se l'indirizzo è nell'intervallo di Tailscale.</summary>
    public static bool IsTailnet(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        var bytes = ip.GetAddressBytes();
        return ip.AddressFamily switch
        {
            AddressFamily.InterNetwork => bytes[0] == 100 && (bytes[1] & 0xC0) == 0x40, // 100.64.0.0/10
            AddressFamily.InterNetworkV6 => bytes[0] == 0xfd && bytes[1] == 0x7a && bytes[2] == 0x11 && bytes[3] == 0x5c && bytes[4] == 0xa1 && bytes[5] == 0xe0, // fd7a:115c:a1e0::/48
            _ => false,
        };
    }

    /// <summary>Vero se l'indirizzo è locale (loopback) o dentro la rete Tailscale.</summary>
    public static bool IsLocalOrTailnet(IPAddress ip) => IPAddress.IsLoopback(ip) || IsTailnet(ip);

    /// <summary>
    /// Vero se <c>http</c> verso questo indirizzo non espone nulla in chiaro: loopback, un indirizzo Tailscale o un nome MagicDNS (<c>*.ts.net</c>, che si risolve solo dentro la tailnet).
    /// Un nome qualunque no: potrebbe puntare a Internet.
    /// </summary>
    public static bool IsSafeForPlainHttp(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.IsLoopback)
            return true;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
            return IsTailnet(ip);
        return uri.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Il primo indirizzo IPv4 di Tailscale di una scheda attiva su questa macchina, o <c>null</c>.</summary>
    public static IPAddress? FindLocal()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && IsTailnet(unicast.Address))
                    return unicast.Address;
            }
        }
        return null;
    }
}
