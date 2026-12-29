namespace GECO.CRM.Web.Components.Ui;

/// <summary>Uno step di <see cref="FunnelChart"/> — variant "success" per gli step finali (Positive/Call).</summary>
public sealed record FunnelStep(string Label, int Count, string Variant = "accent");
