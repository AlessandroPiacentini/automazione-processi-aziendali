namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.8 (`07-roadmap-work-package.md`): verifica, prima che una pratica giri, che ogni
/// <c>calcoli[].riferimento</c>/<c>output[].riferimento</c> a motore <see cref="MotoreCalcoloValori.CSharp"/>
/// risolva davvero contro i registri costruiti dalla composition root dell'host (via
/// <c>AddCalcoloDominio&lt;T&gt;</c>/<c>AddGeneratoreDocumento&lt;T&gt;</c>, <c>Istruttoria.Tools</c>).
/// Funzione pura: nessuna dipendenza da DI, solo dati già risolti — chi la chiama (l'host, all'avvio o
/// prima della prima esecuzione) decide quando.
///
/// <b>Perché non basta V11</b>: quella regola (<c>DefinizioneValidator</c>, Istruttoria.Core) verifica
/// solo che <c>Riferimento</c> sia risolvibile per riflessione a un tipo che IMPLEMENTA
/// <see cref="ICalcoloDominio"/> — una sanity-check statica sul testo della definizione, non che quel
/// tipo sia davvero stato REGISTRATO nella composition root di QUESTO host per QUESTA esecuzione.
/// Prima di questo validatore, un riferimento dichiarato ma mai registrato falliva solo al primo
/// calcolo eseguito, con l'eccezione di <c>CalcoloRunner</c> — tardi, e non prima di aver già
/// attraversato estrazione/confronti/aml/giudice.
/// </summary>
public static class RegistroDominioValidator
{
    /// <summary>Verifica <paramref name="definizione"/> contro i registri forniti. Lancia <see cref="InvalidOperationException"/> con TUTTI i riferimenti mancanti (non solo il primo) se qualcuno manca.</summary>
    public static void Valida(
        DefinizioneFascicolo definizione,
        IReadOnlyDictionary<string, ICalcoloDominio> calcolatori,
        IReadOnlyDictionary<string, IGeneratoreDocumento>? generatori = null)
    {
        var mancanti = new List<string>();

        foreach (var calcolo in definizione.Calcoli)
        {
            if (calcolo.Motore != MotoreCalcoloValori.CSharp)
                continue;
            if (calcolo.Riferimento is not { Length: > 0 } riferimento || !calcolatori.ContainsKey(riferimento))
                mancanti.Add($"calcolo '{calcolo.Id}' → ICalcoloDominio '{calcolo.Riferimento}'");
        }

        foreach (var output in definizione.Output)
        {
            if (output.Motore != MotoreCalcoloValori.CSharp)
                continue;
            if (output.Riferimento is not { Length: > 0 } riferimento || generatori is null || !generatori.ContainsKey(riferimento))
                mancanti.Add($"output '{output.Id}' → IGeneratoreDocumento '{output.Riferimento}'");
        }

        if (mancanti.Count > 0)
            throw new InvalidOperationException(
                $"Definizione '{definizione.Id}': {mancanti.Count} riferimento/i dichiarato/i ma non registrato/i " +
                $"nella composition root dell'host — {string.Join("; ", mancanti)}. Verificare le chiamate " +
                "AddCalcoloDominio<T>(\"riferimento\")/AddGeneratoreDocumento<T>() in Program.cs (o nel composition " +
                "root del run).");
    }
}
