namespace GECO.Omni.Cqs;

/// <summary>Livello di rischio AML risultante dallo screening PEP/liste sanzioni.</summary>
public enum LivelloRischio
{
    /// <summary>Nessun elemento di attenzione: misure di adeguata verifica semplificate.</summary>
    Basso,

    /// <summary>Misure di adeguata verifica ordinarie.</summary>
    Medio,

    /// <summary>Match o segnale di attenzione: richiede misure rafforzate e HIL (FASE 5).</summary>
    Alto,
}

/// <summary>
/// Esito dello screening AML/PEP. <b>Nota:</b> nel demo è uno stub dimostrativo che confronta
/// l'anagrafica del cliente con una lista fittizia (<c>data/cqs-demo/liste/pep-test.json</c>), non
/// un provider AML reale (§4.1 del piano).
/// </summary>
/// <param name="Match">True se il nominativo trova un riscontro nella lista di screening.</param>
/// <param name="MotivoMatch">Descrizione del riscontro trovato. Null se nessun match.</param>
/// <param name="Livello">Livello di rischio risultante.</param>
public sealed record AmlScreeningResult(
    bool Match,
    string? MotivoMatch,
    LivelloRischio Livello);
