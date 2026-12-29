using System.Text.Json;

namespace GECO.Omni.Cqs.Server.Esportazione;

/// <summary>
/// Opzioni di serializzazione per la busta di esportazione (F3.6) — stesso naming snake_case globale
/// (<c>Program.cs</c>), ma SENZA <c>JsonIgnoreCondition.WhenWritingNull</c>: lo schema richiede che
/// <c>decisione</c> sia sempre presente (null o valorizzata), l'omissione globale delle proprietà null
/// romperebbe <c>required</c>. Nessun'altra proprietà nullable dello schema è marcata "required" (es.
/// <c>riferimento_esterno</c>), quindi disattivare l'omissione qui non introduce altre proprietà
/// indesiderate — solo le rende esplicite invece che assenti.
/// </summary>
public static class EsportazioneJson
{
    public static readonly JsonSerializerOptions Opzioni = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}
