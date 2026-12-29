# GECO.Corso.Domain

Entità e regole del corso. Non accede a database, rete o file.

**Dipende da:** nessun altro progetto. Usa il pacchetto ASP.NET Identity per la classe base dell'utente.
**Lo usano:** tutti gli altri.

| File | Contenuto |
|---|---|
| [AccessPolicy.cs](AccessPolicy.cs) | Regola di accesso alle lezioni e calcolo delle lezioni aperte in base alle rate pagate |
| [Enums/Piano.cs](Enums/Piano.cs) | I piani in ordine: Starter, Base, Avanzato, Pro |
| [Entities/Studente.cs](Entities/Studente.cs) | Utente, stato, moduli concessi singolarmente |
| [Entities/Catalogo.cs](Entities/Catalogo.cs) | Moduli, lezioni, allegati, avanzamento |
| [Entities/Pagamenti.cs](Entities/Pagamenti.cs) | Pagamenti ed eventi Stripe già elaborati |
| [Entities/Abbonamenti.cs](Entities/Abbonamenti.cs) | Pagamento a rate |
| [Entities/TentativiPagamento.cs](Entities/TentativiPagamento.cs) | Pagamenti abbandonati o rifiutati |
| [Entities/Analisi.cs](Entities/Analisi.cs) | Visioni dei video e contatori giornalieri |
| [TestoDomande.cs](TestoDomande.cs) | Lettura delle domande dei quiz da testo |
