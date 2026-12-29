using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.CRM.IntegrationTests.Api;

/// <summary>
/// Le API serializzano gli enum come stringa (vedi ConfigureHttpJsonOptions in Program.cs). HttpClient
/// non eredita quella configurazione: senza questo converter, i client di test non riescono a
/// deserializzare le risposte (System.Text.Json si aspetta un numero per un enum di default).
/// </summary>
public static class TestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}
