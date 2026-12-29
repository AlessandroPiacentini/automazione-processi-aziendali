using System.Net;
using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class TailnetAddressTests
{
    [Theory]
    [InlineData("100.64.0.0", true)]
    [InlineData("100.64.10.20", true)]
    [InlineData("100.127.255.255", true)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.0", false)]
    [InlineData("100.0.0.1", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("192.168.1.50", false)]
    [InlineData("172.22.64.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("fd7a:115c:a1e0::2c01:8b2f", true)]
    [InlineData("fd7a:115c:a1e1::1", false)]
    [InlineData("fd7b:115c:a1e0::1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:100.64.1.1", true)]   // IPv4 mappato in IPv6, come lo vede Kestrel su un socket dual-stack
    [InlineData("::ffff:192.168.1.1", false)]
    public void Solo_l_intervallo_di_Tailscale_e_tailnet(string address, bool expected) => Assert.Equal(expected, TailnetAddress.IsTailnet(IPAddress.Parse(address)));

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("100.64.10.20", true)]
    [InlineData("192.168.1.50", false)]
    [InlineData("93.184.216.34", false)]
    public void Locale_o_tailnet(string address, bool expected) => Assert.Equal(expected, TailnetAddress.IsLocalOrTailnet(IPAddress.Parse(address)));

    [Theory]
    [InlineData("http://127.0.0.1:5199", true)]
    [InlineData("http://localhost:5199", true)]
    [InlineData("http://100.64.10.20:5199", true)]
    [InlineData("http://pc.tail000000.ts.net:5199", true)]
    [InlineData("http://PC.TAIL000000.TS.NET:5199", true)]
    [InlineData("http://[fd7a:115c:a1e0::2c01:8b2f]:5199", true)]
    [InlineData("http://192.168.1.10:5199", false)]
    [InlineData("http://example.com", false)]
    [InlineData("http://ts.net.evil.com", false)]
    [InlineData("http://evil-ts.net", false)]
    [InlineData("http://100.63.0.1:5199", false)]
    public void Http_in_chiaro_solo_dove_non_espone_nulla(string url, bool expected) => Assert.Equal(expected, TailnetAddress.IsSafeForPlainHttp(new Uri(url)));
}
