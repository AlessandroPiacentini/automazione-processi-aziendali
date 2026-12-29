using GECO.Omni.Workforce.Orchestration;
using Xunit;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>La Definition of Done (doc 12 §6) come funzione pura: parte da un lavoro perfetto e rompe una cosa per volta.</summary>
public sealed class DefinitionOfDoneTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
    private const string Head = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Acc = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static readonly WorkItem Item = new("wi-00000001", "geco-omni", "Aggiunge il filtro", ["Il filtro riduce la lista"], "media", "gecoomni.dev1", "gecoomni.pm", "omni", T, Branch: "feature/x");

    private static VerificationRecord Ver(Action<Dictionary<string, object?>>? tweak = null)
    {
        var o = new Dictionary<string, object?> { ["sha"] = Head, ["acc"] = Acc, ["build"] = true, ["accOk"] = true, ["cov"] = 85.0 };
        tweak?.Invoke(o);
        return new VerificationRecord("ver-1", "geco-omni", Item.Id, "omni", "feature/x", (string)o["sha"]!, "acc/x", (string?)o["acc"], "gecoomni.testrunner", T, (bool?)o["build"],
            [new("A", "passed"), new("B", "passed"), new("Rosso", "failed")], (bool?)o["accOk"], (double?)o["cov"], string.Empty, false);
    }

    private static VerificationRecord Baseline() => new("ver-0", "geco-omni", null, "omni", "main", "0000", null, null, "gecoomni.testrunner", T, true,
        [new("A", "passed"), new("B", "passed"), new("Rosso", "failed")], null, null, string.Empty, true);

    private static Verdict V(string kind, string agent, bool ok = true, string sha = Head, IReadOnlyList<Finding>? findings = null, bool deps = false, bool depsOk = false, bool arch = false, int minute = 0) =>
        new(Item.Id, kind, agent, ok, "note di prova", findings ?? [], sha, deps, depsOk, arch, T.AddMinutes(minute));

    private static List<Verdict> Good() =>
    [
        V("acceptance", "gecoomni.testdesigner", sha: Acc),
        V("tech", "gecoomni.techlead"),
        V("security", "gecoomni.security"),
    ];

    private static DodInput Input(Action<Dictionary<string, object?>>? ver = null, List<Verdict>? verdicts = null, string diff = "+int x = 1;", VerificationRecord? baseline = null, bool acceptanceConfigured = true,
        int coverageMin = 70, string head = Head, string? acceptanceHead = Acc, VerificationRecord? verification = null) =>
        new(Item, head, acceptanceHead, verification ?? Ver(ver), baseline ?? Baseline(), verdicts ?? Good(), new Dictionary<string, string>(), coverageMin, acceptanceConfigured, diff);

    private static string Unmet(DodResult r) => string.Join(" | ", r.Unmet.Select(c => c.Name));

    [Fact]
    public void Un_lavoro_perfetto_soddisfa_la_DoD()
    {
        var result = DefinitionOfDone.Evaluate(Input());

        Assert.True(result.Satisfied, Unmet(result));
    }

    public static TheoryData<string> Breakages => new()
    {
        "build_rossa", "build_non_prevista", "nessuna_verifica", "ramo_cambiato_dopo_la_verifica", "ramo_accettazione_cambiato", "nuova_regressione", "test_sparito", "nessuna_baseline",
        "accettazione_rossa", "accettazione_non_configurata", "td_non_approva", "td_su_altro_commit", "copertura_bassa", "copertura_non_misurabile", "tech_assente", "tech_respinta", "tech_su_commit_vecchio",
        "security_assente", "security_con_finding_critico", "security_respinta", "segreto_nel_diff", "dipendenza_non_approvata", "architettura_senza_contesto", "autore_e_tech_lead", "td_e_reviewer",
    };

    [Theory]
    [MemberData(nameof(Breakages))]
    public void Ogni_controllo_della_DoD_blocca_da_solo(string caso)
    {
        var input = caso switch
        {
            "build_rossa" => Input(v => v["build"] = false),
            "build_non_prevista" => Input(v => v["build"] = null),
            "nessuna_verifica" => Input() with { Verification = null },
            "ramo_cambiato_dopo_la_verifica" => Input(head: "cccccccccccccccccccccccccccccccccccccccc"),
            "ramo_accettazione_cambiato" => Input(acceptanceHead: "dddddddddddddddddddddddddddddddddddddddd"),
            "nuova_regressione" => Input(verification: Ver() with { Tests = [new("A", "failed"), new("B", "passed"), new("Rosso", "failed")] }),
            "test_sparito" => Input(verification: Ver() with { Tests = [new("A", "passed"), new("Rosso", "failed")] }),
            "nessuna_baseline" => Input() with { Baseline = null },
            "accettazione_rossa" => Input(v => v["accOk"] = false),
            "accettazione_non_configurata" => Input(acceptanceConfigured: false),
            "td_non_approva" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", ok: false, sha: Acc), V("tech", "gecoomni.techlead"), V("security", "gecoomni.security")]),
            "td_su_altro_commit" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: "eeee"), V("tech", "gecoomni.techlead"), V("security", "gecoomni.security")]),
            "copertura_bassa" => Input(v => v["cov"] = 40.0),
            "copertura_non_misurabile" => Input(v => v["cov"] = null),
            "tech_assente" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("security", "gecoomni.security")]),
            "tech_respinta" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead", ok: false), V("security", "gecoomni.security")]),
            "tech_su_commit_vecchio" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead", sha: "vecchio"), V("security", "gecoomni.security")]),
            "security_assente" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead")]),
            "security_con_finding_critico" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead"), V("security", "gecoomni.security", findings: [new("critica", "SQL injection")])]),
            "security_respinta" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead"), V("security", "gecoomni.security", ok: false)]),
            "segreto_nel_diff" => Input(diff: "+password = \"hunter2hunter2\"\n+key = AKIAABCDEFGHIJKLMNOP"),
            "dipendenza_non_approvata" => Input(diff: "+    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"),
            "architettura_senza_contesto" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead", arch: true), V("security", "gecoomni.security")]),
            "autore_e_tech_lead" => Input(verdicts: [V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.dev1"), V("security", "gecoomni.security")]),
            _ => Input(verdicts: [V("acceptance", "gecoomni.security", sha: Acc), V("tech", "gecoomni.techlead"), V("security", "gecoomni.security")]), // il test designer è anche il reviewer
        };

        var result = DefinitionOfDone.Evaluate(input);

        Assert.False(result.Satisfied, $"{caso} non doveva passare");
        Assert.NotEmpty(result.Unmet);
    }

    [Fact]
    public void Le_dipendenze_nuove_passano_solo_se_il_tech_lead_le_approva_e_il_contesto_se_il_tech_lead_lo_chiede_e_il_KK_risponde_dopo()
    {
        var diff = "+    <PackageReference Include=\"Serilog\" Version=\"4.0.0\" />";
        var approved = new List<Verdict> { V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead", deps: true, depsOk: true, arch: true, minute: 1), V("security", "gecoomni.security"), V("context", "gecoomni.knowledge", minute: 2) };

        Assert.True(DefinitionOfDone.Evaluate(Input(verdicts: approved, diff: diff)).Satisfied);

        var contextBeforeTech = new List<Verdict> { V("acceptance", "gecoomni.testdesigner", sha: Acc), V("tech", "gecoomni.techlead", deps: true, depsOk: true, arch: true, minute: 5), V("security", "gecoomni.security"), V("context", "gecoomni.knowledge", minute: 2) };
        Assert.False(DefinitionOfDone.Evaluate(Input(verdicts: contextBeforeTech, diff: diff)).Satisfied); // il contesto è stato scritto prima della review: non conta
    }

    [Fact]
    public void Con_la_soglia_di_copertura_a_zero_la_copertura_non_e_richiesta()
    {
        Assert.True(DefinitionOfDone.Evaluate(Input(v => v["cov"] = null, coverageMin: 0)).Satisfied);
    }

    [Fact]
    public void Un_test_rosso_gia_in_baseline_non_e_una_regressione_ma_uno_che_diventa_verde_si()
    {
        var better = Ver() with { Tests = [new("A", "passed"), new("B", "passed"), new("Rosso", "passed")] };

        Assert.True(DefinitionOfDone.Evaluate(Input(verification: better)).Satisfied);
    }
}
