namespace GECO.Omni.Cqs.Core;

/// <summary>I quattro punti HIL obbligatori del piano (FASE 5.1).</summary>
public enum PuntoHil
{
    /// <summary>Esito dell'adeguata verifica AML, specie se match/misure rafforzate.</summary>
    EsitoAml,

    /// <summary>Merito creditizio / pre-delibera: la macchina non delibera mai da sola (Appendice B del piano).</summary>
    MeritoCredito,

    /// <summary>Invio della richiesta di integrazione documentale al cliente.</summary>
    InvioRichiestaIntegrazione,

    /// <summary>Campo estratto sotto la soglia di confidence (FASE 3.4).</summary>
    CampoBassaConfidence,
}

/// <summary>Una singola richiesta di approvazione umana, pronta per essere posta tramite <c>Tools.Hil</c> (FASE 6).</summary>
/// <param name="Punto">Quale dei quattro punti HIL obbligatori l'ha generata.</param>
/// <param name="Motivo">Perché serve l'approvazione, per il log/audit.</param>
/// <param name="TestoDomanda">Testo della domanda da porre all'operatore umano.</param>
public sealed record RichiestaApprovazione(PuntoHil Punto, string Motivo, string TestoDomanda);

/// <summary>
/// Decide se una pratica ha bisogno di approvazione umana esplicita, sui quattro punti obbligatori
/// del piano (FASE 5.1). Logica pura, deterministica: <b>non</b> crea ancora un <c>AgentQuestion</c>
/// reale (richiede <c>ToolCallId</c>/<c>TraceId</c>/<c>ResumeToken</c> di un run in corso, disponibili
/// solo dentro l'esecuzione di un tool — quel wiring arriva con i tool di FASE 6).
/// </summary>
public static class HilPolicy
{
    private const string MarcatoreBassaConfidence = "Da verificare";

    /// <summary>Valuta tutti i punti HIL applicabili allo stato corrente della pratica.</summary>
    /// <param name="pratica">La pratica, con i documenti e i campi estratti finora.</param>
    /// <param name="aml">Esito dello screening AML, se già eseguito.</param>
    /// <param name="quota">Esito del calcolo quota cedibile, se già eseguito (il merito richiede sempre approvazione).</param>
    /// <param name="completezza">Esito del controllo di completezza, se già eseguito.</param>
    public static IReadOnlyList<RichiestaApprovazione> Valuta(
        Pratica pratica,
        AmlScreeningResult? aml = null,
        QuotaCedibileResult? quota = null,
        CompletezzaResult? completezza = null)
    {
        var richieste = new List<RichiestaApprovazione>();

        if (aml is { Match: true })
        {
            richieste.Add(new RichiestaApprovazione(
                PuntoHil.EsitoAml,
                $"Screening AML positivo (livello {aml.Livello}): {aml.MotivoMatch}",
                $"La pratica {pratica.Id} ha un riscontro nello screening AML/PEP (livello {aml.Livello}). " +
                "Approvare le misure rafforzate e procedere?"));
        }

        if (quota is not null)
        {
            richieste.Add(new RichiestaApprovazione(
                PuntoHil.MeritoCredito,
                "Il merito creditizio e la proposta di delibera richiedono sempre approvazione umana esplicita.",
                $"Pratica {pratica.Id}: quota residua {quota.QuotaResidua:0.00} €, erogabile stimato " +
                $"{quota.ImportoErogabileStimato:0.00} €. Approvare la proposta di delibera?"));
        }

        if (completezza is { Completa: false })
        {
            richieste.Add(new RichiestaApprovazione(
                PuntoHil.InvioRichiestaIntegrazione,
                "L'invio della richiesta di integrazione al cliente richiede conferma umana prima dell'invio.",
                completezza.RichiestaIntegrazioneTesto));
        }

        foreach (var (documento, campo) in pratica.Documenti.SelectMany(d => d.Campi.Select(c => (Documento: d, Campo: c))))
        {
            if (campo.Nota is null || !campo.Nota.Contains(MarcatoreBassaConfidence, StringComparison.OrdinalIgnoreCase))
                continue;

            richieste.Add(new RichiestaApprovazione(
                PuntoHil.CampoBassaConfidence,
                $"Campo '{campo.Nome}' estratto con confidence sotto soglia (documento {documento.Id}, {documento.Tipo}).",
                $"Il campo '{campo.Nome}' del documento {documento.Id} ({documento.Tipo}) ha valore '{campo.Valore}' " +
                "con confidence bassa. Confermare il valore o correggerlo?"));
        }

        return richieste;
    }
}
