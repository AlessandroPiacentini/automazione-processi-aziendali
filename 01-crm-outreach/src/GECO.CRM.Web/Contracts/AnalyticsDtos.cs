using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Web.Contracts;

public sealed record ChannelFunnelDto(int Sent, int? ContactsReached, int Replies, int Positive, int Referrals, int Calls)
{
    public static ChannelFunnelDto FromDomain(ChannelFunnel f) => new(f.Sent, f.ContactsReached, f.Replies, f.Positive, f.Referrals, f.Calls);
}

public sealed record TemplatePerformanceDto(string TemplateKey, int Sent, int Replies, int Positive, int Referrals, int Calls, double ResponseRate, double PositiveRate)
{
    public static TemplatePerformanceDto FromDomain(TemplatePerformance t) => new(t.TemplateKey, t.Sent, t.Replies, t.Positive, t.Referrals, t.Calls, t.ResponseRate, t.PositiveRate);
}

public sealed record AnalyticsDto(ChannelFunnelDto DmFunnel, ChannelFunnelDto MailFunnel, IReadOnlyList<TemplatePerformanceDto> ByTemplate)
{
    public static AnalyticsDto FromDomain(AnalyticsResult r) => new(
        ChannelFunnelDto.FromDomain(r.DmFunnel), ChannelFunnelDto.FromDomain(r.MailFunnel), r.ByTemplate.Select(TemplatePerformanceDto.FromDomain).ToList());
}
