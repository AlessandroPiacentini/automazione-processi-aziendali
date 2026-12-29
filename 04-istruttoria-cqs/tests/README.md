# Test

| Progetto | Cosa verifica | Test |
|---|---|---|
| `Cqs.Motore.Tests` | confronti e definizioni sui fascicoli del corpus | 464 |
| `Cqs.Core.Tests` | quota cedibile, validatori, screening, qualità immagine, estrattori con modello simulato | 213 |
| `Cqs.Parita.Tests` | il motore YAML dà gli stessi risultati della prima versione scritta in C# | 160 |
| `App.IstruttoriaDemoWeb.Tests` | esito per ogni caso dimostrativo, traduzione degli eventi, sicurezza del salvataggio | 156 |
| `Cqs.Tools.Tests` | strumenti per l'agente | 40 |
| `Cqs.Server.Tests` | flusso API, isolamento fra tenant, correzioni, decisioni, registro, log senza dati personali, contratto OpenAPI | 31 |
| `Cqs.Certification.Tests` | qualità dell'estrazione e del giudice | non eseguiti |
| `Cqs.Server.PlaywrightTests` | percorso dell'operatore nel browser | non eseguiti |

Totale: 1.064 test. La maggior parte sostituisce il modello con risposte note, quindi non misura quanto bene un LLM legge i documenti.

## Eseguirli

Un progetto alla volta, senza rete:

```bash
dotnet test tests/GECO.Omni.Cqs.Core.Tests --filter "Category!=Integration"
```

[`eng/test-progetti.sh`](../eng/test-progetti.sh) li esegue in sequenza su una compilazione Release già pronta, esclusi Certification e Playwright.

- I test con `Category=Integration` chiamano un modello vero: servono una chiave e una spesa.
- I test Playwright richiedono i browser installati.

I report di misure passate con il modello vero sono nelle cartelle `reports` di [`data/cqs-demo/corpus`](../data/cqs-demo/corpus). Riguardano la prima versione dell'estrattore.
