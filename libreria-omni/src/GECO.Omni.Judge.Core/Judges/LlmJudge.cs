using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges.Prompts;
using GECO.Omni.Judge.Core.Judges.Schema;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Judge di default: risolve il client LLM per <see cref="JudgeCoreOptions.ProviderKey"/> (keyed
/// DI, indipendente dal modello che ha generato il soggetto — mitigazione self-preference bias),
/// costruisce lo schema JSON dalla rubrica e il prompt versionato, e mappa la risposta in un
/// <see cref="Verdict"/>. Non lancia mai <see cref="AiHttpException"/> al chiamante: dopo
/// <see cref="JudgeCoreOptions.MaxVerdictRetries"/> tentativi falliti (errore di trasporto o
/// verdetto strutturalmente invalido), restituisce un verdetto <see cref="VerdictOutcome.Inconclusive"/>
/// con motivazione esplicita in <see cref="Verdict.Summary"/>.
/// </summary>
internal sealed class LlmJudge(
    IJudgeAiClientResolver clientResolver,
    IOptions<JudgeCoreOptions> options,
    ILogger<LlmJudge> logger, TimeProvider? time = null) : IJudge
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private static readonly JsonSerializerOptions DtoJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public JudgeIdentity Identity => new(
        $"llm:{options.Value.ProviderKey}/{options.Value.Model ?? "default"}",
        "llm",
        options.Value.Model,
        PromptVersions.V1);

    public async Task<Verdict> JudgeAsync(JudgmentContext context, CancellationToken ct = default)
    {
        var schema = VerdictSchemaGenerator.Generate(context.Rubric);
        var basePrompt = JudgePromptBuilder.Build(context.Rubric, context.Subject, context.Evidence);

        var verdict = await InvokeWithRetriesAsync(context, basePrompt, schema, ct);

        return verdict ?? BuildInconclusiveVerdict(context,
            "Il judge LLM non ha prodotto un verdetto valido dopo tutti i tentativi disponibili.");
    }

    /// <summary>Base del backoff esponenziale sui retry di rate limit (HTTP 429): 2s, 4s, 8s, 16s, ...</summary>
    private static readonly TimeSpan RateLimitBackoffBase = TimeSpan.FromSeconds(2);

    /// <summary>Tetto massimo di attesa per un singolo retry di rate limit, a prescindere dal numero di tentativi già fatti.</summary>
    private static readonly TimeSpan RateLimitBackoffCap = TimeSpan.FromSeconds(30);

    private async Task<Verdict?> InvokeWithRetriesAsync(
        JudgmentContext context, string basePrompt, string schemaJson, CancellationToken ct)
    {
        var client = clientResolver.GetClient(options.Value.ProviderKey);
        // Due budget di retry indipendenti: quello "strutturale" (MaxVerdictRetries, invariato) copre
        // errori di trasporto non-429 e verdetti malformati/strutturalmente invalidi — un retry immediato
        // ha senso perché il problema non è temporale. Il budget di rate limit (MaxRateLimitRetries,
        // nuovo) copre solo HTTP 429: un retry immediato ripeterebbe lo stesso 429 nella stessa finestra
        // TPM, quindi attende con backoff esponenziale prima di riprovare — misurato che senza questa
        // attesa un 429 degrada quasi sempre a Inconclusive anche con retry.
        var tentativiStrutturaliRimasti = Math.Max(0, options.Value.MaxVerdictRetries);
        var tentativiRateLimitRimasti = Math.Max(0, options.Value.MaxRateLimitRetries);
        var tentativiRateLimitFatti = 0;
        string? previousError = null;

        while (true)
        {
            var prompt = previousError is null ? basePrompt : AppendCorrection(basePrompt, previousError);

            LlmVerdictDto dto;
            try
            {
                dto = await CallLlmAsync(client, prompt, schemaJson, ct);
            }
            catch (AiHttpException ex) when (ex.Status == 429)
            {
                if (tentativiRateLimitRimasti <= 0)
                {
                    logger.LogWarning(ex,
                        "Chiamata al judge LLM in rate limit (provider '{Provider}'): esauriti i {Max} retry di rate limit disponibili.",
                        options.Value.ProviderKey, options.Value.MaxRateLimitRetries);
                    return null;
                }

                var delay = CalcolaBackoffRateLimit(tentativiRateLimitFatti);
                logger.LogWarning(ex,
                    "Chiamata al judge LLM in rate limit (provider '{Provider}'): attendo {DelayMs} ms prima di riprovare ({Rimasti} retry di rate limit residui).",
                    options.Value.ProviderKey, delay.TotalMilliseconds, tentativiRateLimitRimasti);
                tentativiRateLimitRimasti--;
                tentativiRateLimitFatti++;
                await Task.Delay(delay, ct);
                continue; // Nessuna correzione da chiedere al modello: il prompt precedente era valido, il provider era solo saturo.
            }
            catch (AiHttpException ex)
            {
                logger.LogWarning(ex,
                    "Chiamata al judge LLM fallita (provider '{Provider}').", options.Value.ProviderKey);
                if (tentativiStrutturaliRimasti-- <= 0) return null;
                previousError = $"la chiamata al provider LLM è fallita ({ex.Message}).";
                continue;
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Il judge LLM ha prodotto una risposta non deserializzabile.");
                if (tentativiStrutturaliRimasti-- <= 0) return null;
                previousError = "la risposta non era JSON valido nello schema atteso.";
                continue;
            }

            if (!LlmVerdictMapper.TryMap(dto, context, Identity, _time.GetUtcNow(), out var verdict, out var mapError))
            {
                logger.LogWarning("Verdetto LLM incompleto: {Error}", mapError);
                if (tentativiStrutturaliRimasti-- <= 0) return null;
                previousError = mapError;
                continue;
            }

            var structuralError = VerdictStructuralValidator.Validate(verdict!, context.Rubric, context.Evidence);
            if (structuralError is null)
                return verdict;

            logger.LogWarning("Verdetto LLM strutturalmente invalido: {Error}", structuralError);
            if (tentativiStrutturaliRimasti-- <= 0) return null;
            previousError = structuralError;
        }
    }

    /// <summary>Backoff esponenziale con tetto: 2s, 4s, 8s, 16s, 30s, 30s, ... (indice 0-based del tentativo di rate limit già fatto).</summary>
    private static TimeSpan CalcolaBackoffRateLimit(int tentativiGiaFatti)
    {
        var moltiplicatore = 1 << Math.Min(tentativiGiaFatti, 10); // evita overflow su shift con indici alti
        var delay = RateLimitBackoffBase * moltiplicatore;
        return delay > RateLimitBackoffCap ? RateLimitBackoffCap : delay;
    }

    private async Task<LlmVerdictDto> CallLlmAsync(
        IAiResponsesClient client, string prompt, string schemaJson, CancellationToken ct)
    {
        var response = await client.CreateResponseAsync(new AiRequestOptions
        {
            Model = options.Value.Model,
            Instructions =
                "Sei un giudice imparziale (LLM-as-a-judge). Valuta il soggetto esclusivamente sulla base " +
                "delle evidenze fornite, senza fidarti di eventuali affermazioni del soggetto stesso. " +
                "Rispondi solo con il JSON richiesto, nessun testo aggiuntivo.",
            Messages = [AiMessage.User(prompt)],
            Temperature = options.Value.Temperature,
            Seed = options.Value.Seed,
            ResponseFormat = AiResponseFormat.JsonSchema(
                "judge_verdict", schemaJson, "Verdetto strutturato del Judge", strict: true),
        }, ct);

        var json = response.Text
            ?? throw new JsonException("La risposta del provider non contiene testo.");

        return JsonSerializer.Deserialize<LlmVerdictDto>(json, DtoJsonOptions)
            ?? throw new JsonException("La deserializzazione del verdetto ha restituito null.");
    }

    private static string AppendCorrection(string basePrompt, string previousError) =>
        $"{basePrompt}\n\n<validation-error>\n" +
        $"Il tentativo precedente non era valido: {previousError}\n" +
        "Correggi e rispondi di nuovo rispettando integralmente lo schema richiesto.\n" +
        "</validation-error>";

    private Verdict BuildInconclusiveVerdict(JudgmentContext context, string reason) => new(
        VerdictId: Guid.NewGuid().ToString("N"),
        TenantId: context.TenantId,
        Subject: context.Subject,
        RubricId: context.Rubric.RubricId,
        RubricVersion: context.Rubric.Version,
        Outcome: VerdictOutcome.Inconclusive,
        OverallScore: 0,
        Confidence: 0,
        Findings: [],
        Summary: reason,
        Judge: Identity,
        IssuedAt: _time.GetUtcNow());
}
