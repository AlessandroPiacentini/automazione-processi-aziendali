using System.Diagnostics;

namespace GECO.Omni.Core;

/// <summary>
/// Sorgente centralizzata di <see cref="Activity"/> per l'intero framework GECO.Omni.
/// Registrare l'ascoltatore con <c>ActivitySource.AddActivityListener</c> per raccogliere
/// le tracce in OpenTelemetry, Jaeger, Application Insights, ecc.
/// </summary>
public static class OmniActivitySource
{
    public static readonly ActivitySource Source = new("GECO.Omni");
}
