# Test

716 test: 301 unitari e 415 di integrazione. Framework: xUnit.

```powershell
dotnet test GECO.CRM.slnx                            # tutti, dalla cartella del progetto
dotnet test tests/GECO.CRM.UnitTests                 # solo unitari
dotnet test tests/GECO.CRM.IntegrationTests
```

**Unitari** ([GECO.CRM.UnitTests](GECO.CRM.UnitTests)): regole senza database. Transizioni di stato, lettura dei bounce, classificazione delle risposte, compilazione dei template, normalizzazione dei nomi, hash delle decisioni, calibrazione.

**Integrazione** ([GECO.CRM.IntegrationTests](GECO.CRM.IntegrationTests)): applicazione vera con un database SQLite di prova.

| Cartella | Verifica |
|---|---|
| Mailing | Invio verso un server SMTP finto, blocchi, elaborazione dei messaggi in arrivo |
| Guardrails, Anomalies | Limiti di invio, orari, soglie di arresto |
| Sequences | Avanzamento, rinvio, interruzione |
| Mcp | Strumenti per gli agenti, chiave contro i doppioni |
| Persistence, Predictions | Letture, scritture, statistiche, registro delle decisioni |
| Api, Ui | Accesso, rotte, contenuto delle pagine |
| Altre | Verifica email, schemi degli indirizzi, varianti A/B, dati iniziali, stato del worker |

Non coprono una casella di posta reale, il login su un server OIDC reale e il comportamento nel browser.
I dati nei test sono inventati.
