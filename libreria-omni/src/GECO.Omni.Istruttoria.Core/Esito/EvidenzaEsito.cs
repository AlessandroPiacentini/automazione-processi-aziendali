namespace GECO.Omni.Istruttoria.Core.Esito;

/// <summary>Una riga chiave/valore a corredo di un <see cref="EsitoIstruttoria"/> — equivalente generico e neutro rispetto alla presentazione di <c>EvidenceUi</c> (App.IstruttoriaDemoWeb, che la traduce 1:1 per l'SSE): vive qui perché è la libreria a deciderne il contenuto (F2.4), non l'host.</summary>
public sealed record EvidenzaEsito(string Chiave, string Valore);

/// <summary>Una causa bloccante trovata — un confronto violato o un disaccordo, con la famiglia (quale storia raccontare, <c>FamigliaConfrontoValori</c>) usata da <see cref="DerivatoreEsito"/> per titolo e descrizione.</summary>
public sealed record CausaBloccante(string Nome, string Dettaglio, string Famiglia);
