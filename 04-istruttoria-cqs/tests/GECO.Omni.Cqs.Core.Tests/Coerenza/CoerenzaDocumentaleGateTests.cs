using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Tests.Fakes;
using GECO.Omni.Judge;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class CoerenzaDocumentaleGateTests
{
    private static Pratica PraticaDiTest(params DocumentoPratica[] documenti) =>
        new("pratica-1", "tenant-1", Platea.DipendentePrivato, documenti);

    private static Verdict Verdetto(VerdictOutcome outcome, double score, IReadOnlyList<CriterionFinding> findings) =>
        new(
            VerdictId: "verdict-1",
            TenantId: "tenant-1",
            Subject: new JudgmentSubject.Custom("pratica-1", "cqs-pratica", new Dictionary<string, string>()),
            RubricId: CoerenzaDocumentaleGate.RubricId,
            RubricVersion: "1.0.0",
            Outcome: outcome,
            OverallScore: score,
            Confidence: 0.9,
            Findings: findings,
            Summary: "Riepilogo di test.",
            Judge: new JudgeIdentity("test-judge", "heuristic"),
            IssuedAt: DateTimeOffset.UtcNow);

    [Fact]
    public async Task Fascicolo_coerente_produce_esito_coerente_senza_incongruenze()
    {
        var pratica = PraticaDiTest(
            new DocumentoPratica("doc-cu", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-cu")]),
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1600.00", 0.93, "doc-busta")]));

        var esito = new JudgmentResult(
            Verdetto(VerdictOutcome.Pass, 1.0, []),
            null,
            new PolicyOutcome([new PolicyDecision(PolicyAction.ReportOnly, "Nessuna anomalia rilevata.")], WasGated: false, EscalatedToHuman: false));

        var judgeService = new FakeJudgeService(esito);
        var gate = new CoerenzaDocumentaleGate(judgeService);

        var risultato = await gate.ValutaAsync(pratica);

        Assert.True(risultato.Coerente);
        Assert.Empty(risultato.Incongruenze);

        Assert.NotNull(judgeService.UltimaRichiesta);
        Assert.Equal(CoerenzaDocumentaleGate.RubricId, judgeService.UltimaRichiesta!.RubricId);
        Assert.Equal("tenant-1", judgeService.UltimaRichiesta.TenantId);
        Assert.Equal(2, judgeService.UltimaRichiesta.InlineEvidence?.Count);
    }

    [Fact]
    public async Task Fascicolo_con_reddito_incoerente_viene_bloccato_dal_judge_caso_5()
    {
        var pratica = PraticaDiTest(
            new DocumentoPratica("doc-cu", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-cu")]),
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1200.00", 0.93, "doc-busta")]));

        var findings = new[]
        {
            new CriterionFinding(
                "coerenza-reddito",
                VerdictOutcome.Fail,
                Score: 0.0,
                Confidence: 0.9,
                Severity: EvidenceSeverity.Error,
                Rationale: "Il netto mensile in busta paga (1.200) non coincide con quello in CU (1.600).",
                Citations: [new EvidenceRef("doc-cu:NettoMensile"), new EvidenceRef("doc-busta:NettoMensile")]),
        };

        var esito = new JudgmentResult(
            Verdetto(VerdictOutcome.Fail, 0.2, findings),
            null,
            new PolicyOutcome(
                [new PolicyDecision(PolicyAction.Gate, "Criterio gating 'coerenza-reddito' fallito.")],
                WasGated: true,
                EscalatedToHuman: false));

        var judgeService = new FakeJudgeService(esito);
        var gate = new CoerenzaDocumentaleGate(judgeService);

        var risultato = await gate.ValutaAsync(pratica);

        // Accettazione FASE 4.5: il caso incoerenza/frode viene bloccato, non fatto passare.
        Assert.False(risultato.Coerente);
        Assert.Contains(risultato.Incongruenze, i => i.Contains("coerenza-reddito"));
        Assert.Contains(risultato.Motivazioni, m => m.Contains("Gate"));
    }

    [Fact]
    public async Task Evidenze_costruite_includono_provenienza_e_confidence_di_ogni_campo()
    {
        var pratica = PraticaDiTest(
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1600.00", 0.4, "doc-busta", "Da verificare: confidence sotto soglia.")]));

        var esito = new JudgmentResult(
            Verdetto(VerdictOutcome.Pass, 1.0, []),
            null,
            new PolicyOutcome([], WasGated: false, EscalatedToHuman: false));

        var judgeService = new FakeJudgeService(esito);
        var gate = new CoerenzaDocumentaleGate(judgeService);

        await gate.ValutaAsync(pratica);

        var evidenza = Assert.Single(judgeService.UltimaRichiesta!.InlineEvidence!);
        Assert.Equal("cqs.campo-estratto", evidenza.Kind);
        Assert.Contains("doc-busta", evidenza.Source);
        Assert.Contains("NettoMensile", evidenza.Content);
        Assert.Contains("Da verificare", evidenza.Content);
    }
}
