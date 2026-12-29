using System.Text;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>Una variante proposta dal compositore (passo 2, spec §5.2).</summary>
public sealed record VarianteComposta(string Id, string Nome, bool Predefinita);

/// <summary>
/// Un documento selezionato al passo 3 (spec §5.2), con la sua applicabilità: <c>"sempre"</c> (in
/// <c>checklist.comuni</c>), <c>"variante"</c> (in <c>checklist.per_variante</c> per ciascun id in
/// <see cref="Varianti"/>), o <c>"facoltativo"</c> (in <c>documenti:</c> ma in nessuna checklist).
/// </summary>
public sealed record DocumentoComposto(string Id, string Applicabilita, IReadOnlyList<string>? Varianti);

/// <summary>Un confronto confermato dall'utente al passo 4 (spec §5.2), uscita di <see cref="ProponiConfrontiService"/>.</summary>
public sealed record ConfrontoConfermato(string NomeCampo, IReadOnlyList<string> DocumentiCoinvolti, string Tipo, double? TolleranzaRelativa, IReadOnlyList<string>? Normalizza);

/// <summary>L'intera uscita del compositore guidato (passi 1-4, spec §5.2) prima della generazione YAML.</summary>
public sealed record RichiestaComposizione(
    string Id,
    string Nome,
    string Descrizione,
    string Icona,
    IReadOnlyList<VarianteComposta> Varianti,
    IReadOnlyList<DocumentoComposto> Documenti,
    IReadOnlyList<ConfrontoConfermato> Confronti);

/// <summary>
/// Genera il testo YAML di una definizione prodotto dall'uscita del compositore guidato
/// — vincolo C1: **non introduce un secondo
/// percorso di codice**, produce solo testo YAML che il chiamante deve comunque far passare da
/// <see cref="FileSystemDefinizioneStore.CaricaTesto"/> (stesso loader, stesso validatore di ogni altra
/// definizione). Ogni voce <c>documenti:</c> è un <c>usa:</c> puro sul catalogo (nessun
/// <c>solo_campi</c>/<c>campi_extra</c>: il compositore, a differenza dell'editor YAML manuale, lavora a
/// grana di documento intero — spec §5.2 non prevede un passo di selezione campi). L'uscita porta
/// sempre <c>attendibilita.livello: bozza</c> e la nota "Composto in sessione, non rivisto." (spec,
/// ultimo paragrafo di §5.2) — mai un livello più alto, non c'è stata alcuna ricerca/revisione umana.
/// </summary>
public static class CompositoreYaml
{
    /// <param name="r">L'uscita dei passi 1-4 del compositore.</param>
    /// <param name="catalogo">Il catalogo condiviso corrente — usato solo per rilevare i nomi campo (validatori automatici), mai per risolvere <c>usa:</c> qui: quella risoluzione la fa il loader quando il chiamante valida il testo prodotto.</param>
    public static string Genera(RichiestaComposizione r, Catalogo? catalogo)
    {
        var catalogoPerId = catalogo?.Documenti.ToDictionary(d => d.Id) ?? new Dictionary<string, DocumentoDefinito>();
        var sb = new StringBuilder();

        sb.AppendLine("schema: 1");
        sb.AppendLine($"id: {r.Id}");
        sb.AppendLine($"nome: {Q(r.Nome)}");
        sb.AppendLine($"descrizione: {Q(r.Descrizione)}");
        sb.AppendLine($"icona: {Q(r.Icona)}");
        sb.AppendLine();
        sb.AppendLine("attendibilita:");
        sb.AppendLine("  livello: bozza");
        sb.AppendLine("  fonti: []");
        sb.AppendLine("  note: \"Composto in sessione, non rivisto.\"");
        sb.AppendLine();

        sb.AppendLine("varianti:");
        foreach (var v in r.Varianti)
            sb.AppendLine($"  - {{id: {v.Id}, nome: {Q(v.Nome)}{(v.Predefinita ? ", predefinita: true" : "")}}}");
        sb.AppendLine();

        sb.AppendLine("documenti:");
        foreach (var d in r.Documenti)
            sb.AppendLine($"  - usa: {d.Id}");
        sb.AppendLine();

        sb.AppendLine("checklist:");
        var comuni = r.Documenti.Where(d => d.Applicabilita == "sempre").Select(d => d.Id).ToList();
        sb.AppendLine($"  comuni: [{string.Join(", ", comuni)}]");
        sb.AppendLine("  per_variante:");
        var perVarianteEmesso = false;
        foreach (var v in r.Varianti)
        {
            var perQuestaVariante = r.Documenti
                .Where(d => d.Applicabilita == "variante" && (d.Varianti ?? []).Contains(v.Id))
                .Select(d => d.Id)
                .ToList();
            if (perQuestaVariante.Count == 0)
                continue;
            perVarianteEmesso = true;
            sb.AppendLine($"    {v.Id}: [{string.Join(", ", perQuestaVariante)}]");
        }
        if (!perVarianteEmesso)
            sb.AppendLine("    {}");
        sb.AppendLine();

        var validatori = new List<(string Campo, string Tipo)>();
        var nomiCampoUsati = r.Documenti
            .Select(d => catalogoPerId.GetValueOrDefault(d.Id))
            .Where(d => d is not null)
            .SelectMany(d => d!.Campi.Select(c => c.Nome))
            .ToHashSet();
        if (nomiCampoUsati.Contains("CodiceFiscale"))
            validatori.Add(("CodiceFiscale", "codice-fiscale-it"));
        if (nomiCampoUsati.Contains("Iban"))
            validatori.Add(("Iban", "iban"));
        if (validatori.Count == 0)
        {
            sb.AppendLine("validatori: []");
        }
        else
        {
            sb.AppendLine("validatori:");
            foreach (var (campo, tipo) in validatori)
                sb.AppendLine($"  - {{campo: {campo}, tipo: {tipo}, gravita: bloccante}}");
        }
        sb.AppendLine();

        sb.AppendLine("confronti:");
        foreach (var c in r.Confronti)
        {
            sb.AppendLine($"  - id: {IdDa(c.NomeCampo)}");
            sb.AppendLine($"    nome: \"Coerenza di {c.NomeCampo} fra i documenti\"");
            sb.AppendLine($"    tipo: {c.Tipo}");
            sb.AppendLine($"    campo: {c.NomeCampo}");
            if (c.TolleranzaRelativa is { } tol)
                sb.AppendLine($"    tolleranza_relativa: {tol.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            if (c.Normalizza is { Count: > 0 })
                sb.AppendLine($"    normalizza: [{string.Join(", ", c.Normalizza)}]");
            sb.AppendLine("    gravita: bloccante");
        }
        sb.AppendLine();

        sb.AppendLine("esclusi_da_confronto_automatico: []");
        sb.AppendLine();
        sb.AppendLine("aml: {attivo: false}");
        sb.AppendLine();
        sb.AppendLine("calcoli: []");
        sb.AppendLine();
        sb.AppendLine("fermate:");
        sb.AppendLine("  - {id: decisione, quando: sempre, domanda: \"Approvi l'avanzamento?\"}");
        sb.AppendLine();

        sb.AppendLine("pipeline:");
        sb.AppendLine("  - {id: ingresso, nome: \"Ingresso & qualità\", capacita: ingresso}");
        sb.AppendLine("  - {id: lettura, nome: \"Lettura documenti\", capacita: estrazione}");
        if (validatori.Count > 0)
            sb.AppendLine("  - {id: formali, nome: \"Controlli formali\", capacita: validatori}");
        if (r.Confronti.Count > 0)
            sb.AppendLine("  - {id: crossdoc, nome: \"Riscontro cross-documento\", capacita: confronti}");
        sb.AppendLine("  - {id: calcoli, nome: \"Completezza\", capacita: calcoli-completezza}");
        sb.AppendLine("  - {id: esito, nome: \"Esito → umano\", capacita: decisione}");
        sb.AppendLine();

        sb.AppendLine("giudice: {attivo: false}");
        sb.AppendLine();
        sb.AppendLine("stima_manuale: {minuti_per_pratica: 0, fonte: \"Composto in sessione, non stimato.\"}");

        return sb.ToString();
    }

    private static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";

    private static string IdDa(string nomeCampo)
    {
        // NettoMensile -> netto-mensile-coerente (kebab-case dell'identificatore PascalCase)
        var kebab = System.Text.RegularExpressions.Regex.Replace(nomeCampo, "(?<!^)([A-Z])", "-$1").ToLowerInvariant();
        return kebab + "-coerente";
    }
}
