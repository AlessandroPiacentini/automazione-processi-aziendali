namespace GECO.CRM.Domain.Repositories;

/// <summary>Funnel di un canale (DM o Email). Sent per DM = contatti con ≥1 invio; per Email = eventi di invio (vedi ContactsReached per i contatti distinti). Positive = solo esito Positiva; Referrals è separato, non incluso in Positive.</summary>
public sealed record ChannelFunnel(int Sent, int? ContactsReached, int Replies, int Positive, int Referrals, int Calls);

public sealed record TemplatePerformance(string TemplateKey, int Sent, int Replies, int Positive, int Referrals, int Calls, double ResponseRate, double PositiveRate);

public sealed record AnalyticsResult(ChannelFunnel DmFunnel, ChannelFunnel MailFunnel, IReadOnlyList<TemplatePerformance> ByTemplate);
