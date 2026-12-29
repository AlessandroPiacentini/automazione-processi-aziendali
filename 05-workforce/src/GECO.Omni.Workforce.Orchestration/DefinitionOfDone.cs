using System.Globalization;
using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Un controllo della Definition of Done e il suo esito.</summary>
/// <param name="Name">Il controllo.</param>
/// <param name="Met">Soddisfatto.</param>
/// <param name="Detail">Perché sì o perché no.</param>
public sealed record DodCheck(string Name, bool Met, string Detail);

/// <summary>L'esito della Definition of Done.</summary>
/// <param name="Checks">Tutti i controlli, in ordine.</param>
public sealed record DodResult(IReadOnlyList<DodCheck> Checks)
{
    /// <summary>Vero se tutti i controlli sono soddisfatti.</summary>
    public bool Satisfied => Checks.All(c => c.Met);

    /// <summary>Quelli che mancano.</summary>
    public IEnumerable<DodCheck> Unmet => Checks.Where(c => !c.Met);
}

/// <summary>Tutto ciò che serve per giudicare un work item: l'evidenza raccolta dal codice, non dichiarata dagli agenti.</summary>
/// <param name="Item">Il lavoro.</param>
/// <param name="Head">Il commit attuale del suo ramo.</param>
/// <param name="AcceptanceHead">Il commit attuale del ramo dei test di accettazione usato nell'ultima verifica (null se non ce n'è).</param>
/// <param name="Verification">L'ultima verifica del work item.</param>
/// <param name="Baseline">La baseline del repository.</param>
/// <param name="Verdicts">I verdetti, dal più vecchio.</param>
/// <param name="Roles">I ruoli del reparto (nome → id agente).</param>
/// <param name="CoverageMinimum">Soglia di copertura sulle righe modificate (0 = non richiesta).</param>
/// <param name="AcceptanceConfigured">Il reparto ha un comando di accettazione.</param>
/// <param name="Diff">Il diff del ramo rispetto al ramo base (solo righe aggiunte rilevanti).</param>
public sealed record DodInput(WorkItem Item, string? Head, string? AcceptanceHead, VerificationRecord? Verification, VerificationRecord? Baseline, IReadOnlyList<Verdict> Verdicts,
    IReadOnlyDictionary<string, string> Roles, int CoverageMinimum, bool AcceptanceConfigured, string Diff);

/// <summary>
/// La Definition of Done di un lavoro di sviluppo (doc 12 §6), valutata <b>dal codice</b> sull'evidenza che il control plane ha raccolto: build e test eseguiti da lui, verdetti dei ruoli designati
/// legati al commit che hanno visto, separazione dei compiti (ORG-9). Un commit nuovo dopo una verifica o un verdetto li rende obsoleti.
/// </summary>
public static class DefinitionOfDone
{
    private static readonly Regex Dependency = new(
        @"^\+\s*(<PackageReference\s+Include=|<PackageVersion\s+Include=|""[@A-Za-z0-9_./-]+""\s*:\s*""[\^~<>=*0-9][^""]*""\s*,?\s*$|[A-Za-z0-9_.-]+(==|>=|~=)[0-9])",
        RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(2));

    /// <summary>Valuta il work item.</summary>
    /// <param name="input">Le evidenze.</param>
    public static DodResult Evaluate(DodInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var checks = new List<DodCheck>();
        var v = input.Verification;
        var currentVerification = v is not null && input.Head is not null && v.Sha == input.Head
                                  && (v.AcceptanceSha is null || v.AcceptanceSha == input.AcceptanceHead);

        // 1. build verde sul commit attuale
        checks.Add(v is null ? new("Build verde", false, "Nessuna verifica eseguita: chiedi run_verification al Test Runner.")
            : !currentVerification ? new("Build verde", false, "Il ramo è cambiato dopo l'ultima verifica: va rifatta.")
            : v.BuildOk == true ? new("Build verde", true, "Compila.")
            : new("Build verde", false, v.BuildOk is null ? "Il reparto non ha un comando di build: la DoD non è verificabile." : "La build è fallita."));

        // 2. nessuna regressione rispetto alla baseline
        if (input.Baseline is null)
            checks.Add(new("Nessuna regressione", false, "Manca la baseline del ramo base (si registra all'onboarding)."));
        else if (!currentVerification)
            checks.Add(new("Nessuna regressione", false, "Serve una verifica aggiornata."));
        else
        {
            var baselineFailing = input.Baseline.Tests.Where(t => t.Outcome == "failed").Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            var baselinePassing = input.Baseline.Tests.Where(t => t.Outcome == "passed").Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            var failedNow = v!.Tests.Where(t => t.Outcome == "failed").Select(t => t.Name).ToList();
            var regressions = failedNow.Where(n => !baselineFailing.Contains(n)).ToList();
            var vanished = baselinePassing.Except(v.Tests.Select(t => t.Name), StringComparer.Ordinal).ToList();
            checks.Add(regressions.Count == 0 && vanished.Count == 0
                ? new("Nessuna regressione", true, $"{v.Tests.Count(t => t.Outcome == "passed")} test verdi; già rossi in baseline: {failedNow.Count}.")
                : new("Nessuna regressione", false, (regressions.Count > 0 ? $"Nuovi fallimenti: {Names(regressions)}. " : string.Empty) + (vanished.Count > 0 ? $"Test della baseline spariti: {Names(vanished)}." : string.Empty)));
        }

        // 3. test di accettazione del Test Designer, verdi e dichiarati dal Test Designer sul commit che è stato eseguito
        var acceptanceVerdict = Latest(input.Verdicts, "acceptance");
        if (!input.AcceptanceConfigured)
            checks.Add(new("Test di accettazione", false, "Il reparto non ha un comando per i test di accettazione."));
        else if (!currentVerification || v!.AcceptanceOk is null)
            checks.Add(new("Test di accettazione", false, "Nessuna verifica corrente con i test di accettazione (serve il ramo del Test Designer)."));
        else if (acceptanceVerdict is not { Approved: true } || acceptanceVerdict.Sha != v.AcceptanceSha)
            checks.Add(new("Test di accettazione", false, "Il Test Designer non ha approvato i test eseguiti (verdetto mancante o su un altro commit)."));
        else
            checks.Add(v.AcceptanceOk == true ? new("Test di accettazione", true, "Verdi.") : new("Test di accettazione", false, "Alcuni test di accettazione falliscono."));

        // 4. copertura sulle righe modificate
        if (input.CoverageMinimum > 0)
        {
            checks.Add(!currentVerification ? new("Copertura delle righe modificate", false, "Serve una verifica aggiornata.")
                : v!.CoveragePercent is null ? new("Copertura delle righe modificate", false, "Non misurabile: il reparto non ha un comando di copertura (o non ci sono righe di codice modificate misurabili).")
                : v.CoveragePercent >= input.CoverageMinimum ? new("Copertura delle righe modificate", true, $"{v.CoveragePercent.Value.ToString("0.#", CultureInfo.InvariantCulture)}% (soglia {input.CoverageMinimum}%).")
                : new("Copertura delle righe modificate", false, $"{v.CoveragePercent.Value.ToString("0.#", CultureInfo.InvariantCulture)}%, la soglia è {input.CoverageMinimum}%."));
        }

        // 5. ORG-9: autore, test designer e revisori sono persone diverse
        var tech = Latest(input.Verdicts, "tech");
        var security = Latest(input.Verdicts, "security");
        var people = new[] { ("autore", input.Item.Author), ("test designer", acceptanceVerdict?.Agent), ("tech lead", tech?.Agent), ("reviewer sicurezza", security?.Agent) };
        var duplicates = people.Where(p => p.Item2 is not null).GroupBy(p => p.Item2!, StringComparer.Ordinal).Where(g => g.Count() > 1).ToList();
        checks.Add(duplicates.Count == 0 ? new("Separazione dei ruoli (ORG-9)", true, "Autore, test designer e revisori sono distinti.")
            : new("Separazione dei ruoli (ORG-9)", false, string.Join("; ", duplicates.Select(g => $"{g.Key} ha il ruolo di {string.Join(" e ", g.Select(p => p.Item1))}"))));

        // 6. review del Tech Lead e della sicurezza sul commit attuale
        checks.Add(tech is null || tech.Sha != input.Head ? new("Review del Tech Lead", false, "Manca la review del Tech Lead sull'ultimo commit.")
            : tech.Approved ? new("Review del Tech Lead", true, "Approvata.") : new("Review del Tech Lead", false, "Respinta: " + Short(tech.Notes)));
        var open = security?.Findings.Where(f => f.Severity is "alta" or "critica").ToList() ?? [];
        checks.Add(security is null || security.Sha != input.Head ? new("Review di sicurezza", false, "Manca la review di sicurezza sull'ultimo commit.")
            : !security.Approved ? new("Review di sicurezza", false, "Respinta: " + Short(security.Notes))
            : open.Count > 0 ? new("Review di sicurezza", false, $"{open.Count} finding alti o critici ancora aperti.")
            : new("Review di sicurezza", true, "Nessun finding alto o critico."));

        // 7. nessun segreto, nessuna dipendenza non approvata
        var secret = SecretRedactor.Redact(input.Diff) != input.Diff;
        checks.Add(secret ? new("Nessun segreto", false, "Il diff contiene qualcosa che sembra un segreto.") : new("Nessun segreto", true, "Nessun segreto rilevato."));
        var newDependencies = Dependency.IsMatch(input.Diff) || tech?.NewDependencies == true;
        checks.Add(!newDependencies ? new("Dipendenze", true, "Nessuna nuova dipendenza.")
            : tech is { DependenciesApproved: true } && tech.Sha == input.Head ? new("Dipendenze", true, "Nuove dipendenze approvate dal Tech Lead (vanno citate nel report).")
            : new("Dipendenze", false, "Ci sono nuove dipendenze: il Tech Lead deve approvarle (dipendenze_approvate) e dichiararle."));

        // 8. contesto aggiornato se è cambiata l'architettura
        if (tech?.ChangesArchitecture == true)
        {
            var context = Latest(input.Verdicts, "context");
            checks.Add(context is { Approved: true } && context.At >= tech.At ? new("docs/context aggiornato", true, "Il Knowledge Keeper ha aggiornato il contesto.")
                : new("docs/context aggiornato", false, "La modifica cambia architettura o dominio: il Knowledge Keeper deve aggiornare docs/context e registrare il verdetto context."));
        }

        return new DodResult(checks);
    }

    private static Verdict? Latest(IReadOnlyList<Verdict> verdicts, string kind) => verdicts.LastOrDefault(v => v.Kind == kind);

    private static string Names(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" (+{names.Count - 5})" : string.Empty);

    private static string Short(string text) => text.Length > 160 ? text[..160] + "…" : text;
}
