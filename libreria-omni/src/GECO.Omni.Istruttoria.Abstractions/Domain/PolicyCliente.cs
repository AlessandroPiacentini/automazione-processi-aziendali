namespace GECO.Omni.Istruttoria;

/// <summary>
/// Una "manopola" di Policy Cliente (Livello 2): una soglia/margine che il PRODOTTO dichiara come
/// personalizzabile dal cliente — mai un valore libero, un nome + un tipo + un intervallo ammissibile
/// decisi dal prodotto, non dal cliente. Dichiarata in due posti possibili (Punto Policy Cliente,
/// `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026): <c>comune/documenti.yaml</c> (manopole comuni a
/// più prodotti — tolleranza di confronto, margine scadenza, fuso) o dentro un prodotto specifico
/// (`prodotti/cqs.yaml`) per manopole che ha senso personalizzare solo lì. Tappa A: solo manopole
/// <c>decimal</c> — string/bool/int (provider LLM, regione, zero-retention) arriveranno con
/// l'infrastruttura, non qui.
/// </summary>
public sealed record ManopolaPolicy(
    string Nome,
    bool Obbligatoria,
    decimal? Default,
    decimal? IntervalloMin,
    decimal? IntervalloMax,
    string Descrizione);

/// <summary>
/// Il file di Policy Cliente di un prodotto, caricato e validato contro le <see cref="ManopolaPolicy"/>
/// che quel prodotto dichiara (comune + specifiche) — MAI un valore non dichiarato: un nome sconosciuto
/// nel file del cliente è un errore di caricamento, non un'impostazione ignorata (stessa disciplina
/// delle regole V di `DefinizioneValidator`). <see cref="Hash"/> è lo SHA256 del contenuto canonico
/// (prodotto + versione + valori, ordine deterministico) — la prova che <see cref="Versione"/> (l'etichetta
/// leggibile che un cliente/revisore riconosce, es. "2026-09 rev.2") non è stata alterata: il revisore
/// legge l'etichetta, l'hash regge in contestazione. Entrambi vanno registrati nell'audit di ogni
/// pratica (<c>PraticaGenerica.PolicyVersioneSoglie</c>/<c>PolicyHashSoglie</c>) — un cambio di policy
/// non altera mai retroattivamente una pratica già decisa.
/// </summary>
public sealed record PolicyClienteRisolta(
    string Prodotto,
    string Versione,
    string Hash,
    IReadOnlyDictionary<string, decimal> Valori);
