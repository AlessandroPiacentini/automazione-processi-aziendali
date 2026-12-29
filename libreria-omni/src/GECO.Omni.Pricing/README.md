# GECO.Omni.Pricing

Catalogo prezzi modelli LLM per il framework Omni. Struttura multi-provider, attualmente popolato solo per OpenAI.

## Tipi chiave

| Tipo | Ruolo |
|---|---|
| `ModelPricing` | Record `(Provider, Model, InputPricePer1MUsd, OutputPricePer1MUsd, CachedInput?, CacheWrite?, LongContext…)` con `CalculateUsd` / `CalculateEur` (anche con token in cache e scritti in cache). |
| `IModelPricingProvider` | Lookup `(provider, model) -> ModelPricing?`. |
| `DefaultModelPricingProvider` | Impl che dispatcha per provider. OpenAI implementato, altri scaffolded. |
| `Providers.OpenAi.OpenAiPricing` | Legge il prezzo dalla scheda del modello in `AiModelCatalog` (`GECO.Omni.Providers.OpenAi.Catalog`), fonte developers.openai.com/api/docs/pricing verificata 2026-09-30; tiene a parte solo i modelli usciti dal listino (`o1-mini`, `gpt-4-turbo`). Accetta gli snapshot datati. |
| `Currencies.CurrencyConverter` | USD <-> EUR @ 0.92 hard-coded. |

## Modelli OpenAI inclusi (USD per 1M token, Standard)

Estratto; i prezzi completi sono nelle schede di `AiModelCatalog` (`AiModelCatalog.OpenAi.cs`).

| Model | Input | Input in cache | Scrittura cache | Output | Contesto lungo |
|---|---|---|---|---|---|
| `gpt-6-astra` | 10.00 | 1.00 | 12.50 | 50.00 | sì |
| `gpt-6.1-sol` | 2.00 | 0.10 | 2.50 | 10.00 | sì |
| `gpt-6-sol` | 2.00 | 0.20 | 2.50 | 10.00 | sì |
| `gpt-6-luna` | 0.10 | 0.01 | 0.125 | 0.50 | no |
| `gpt-5.6-sol` (promo fino al 21/11/2026) | 4.00 | 0.40 | 5.00 | 20.00 | sì |
| `gpt-5.6-terra` | 2.00 | 0.20 | 2.50 | 12.00 | sì |
| `gpt-5.6-luna` | 0.20 | 0.02 | 0.25 | 1.20 | no |
| `gpt-5.5` | 5.00 | 0.50 | — | 30.00 | sì |
| `gpt-5.4` / `-mini` / `-nano` | 2.50 / 0.75 / 0.20 | 0.25 / 0.075 / 0.02 | — | 15.00 / 4.50 / 1.25 | solo 5.4 |
| `gpt-4.1` / `-mini` | 2.00 / 0.40 | 0.50 / 0.10 | — | 8.00 / 1.60 | no |

Contesto lungo: oltre 272.000 token di input l'intera richiesta costa ×2 in input (anche in cache) e
×1,5 in output. Non coperti: Batch/Flex (−50%), Fast (×2), +10% data residency sui modelli dal 5/3/2026.

## Utilizzo

```csharp
services.AddModelPricing();

var provider = sp.GetRequiredService<IModelPricingProvider>();
var p = provider.GetPricing("openai", "gpt-4.1");
if (p is not null)
{
    var costUsd = p.CalculateUsd(inputTokens: 12_000, outputTokens: 800);
    // con la cache del prompt (i token in cache sono già compresi nell'input)
    var costCache = p.CalculateUsd(inputTokens: 12_000, outputTokens: 800, cachedInputTokens: 10_000);
    var costEur = p.CalculateEur(inputTokens: 12_000, outputTokens: 800);
}
```

## Aggiornare i prezzi

I prezzi OpenAI cambiano periodicamente. Quando OpenAI annuncia un cambio:
1. Aggiornare la tabella `prezzi` in `tools/ModelCatalog/genera.py` e rigenerare `AiModelCatalog.OpenAi.cs`
.
2. Aggiornare la data di verifica (`VERIFICATO` nel generatore).
3. Bumpare anche `GECO.Omni.Providers.OpenAi.Catalog`, che contiene il catalogo, poi la versione MinVer del package (tag git `GECO.Omni.Pricing-v<X>.<Y>.<Z>`).

Override via JSON bundle (`bundle/pricing.json`) è previsto come estensione futura: l'idea è registrare un secondo `IModelPricingProvider` con priorità maggiore che legge dal bundle e fa fallback al default.

## Architettura multi-provider

`DefaultModelPricingProvider.GetPricing(provider, model)` dispatcha su `provider`:

- `openai` → `OpenAiPricing.Get(model)` (implementato)
- `anthropic` → futuro: `Providers.Anthropic.AnthropicPricing.Get(model)`
- `google` → futuro
- `_` → `null` (unknown provider)

Aggiungere un provider:
1. Crea `Providers/<Vendor>/<Vendor>Pricing.cs` con tabella statica + `Get(model)`.
2. Aggiungi un case nel `switch` di `DefaultModelPricingProvider`.

## Out of scope

- Cache TTL per provider remoti.
- Volume discount / contract pricing per-tenant.
- Multi-currency oltre USD/EUR.
