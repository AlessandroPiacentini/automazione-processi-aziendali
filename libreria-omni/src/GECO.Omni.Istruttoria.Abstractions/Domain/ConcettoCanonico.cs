namespace GECO.Omni.Istruttoria;

/// <summary>Da quale campo di quale documento è alimentato un <see cref="ConcettoCanonico"/>.</summary>
public sealed record AliasConcetto(string DocumentoId, string Campo);

/// <summary>
/// Punto 3 — obbligo assicurativo: un fatto reale che
/// compare con nomi di campo diversi su documenti diversi (<c>Secci.ImportoTotaleCredito</c>,
/// <c>AllegatoB1Noipa.ImportoFinanziamento</c> — lo stesso importo finanziato, ogni documento parla la
/// propria lingua). Terza occorrenza della stessa forma in questo prodotto (dopo
/// <c>NettoMensileCertificato</c> e <c>DataEmissione</c>, risolte caso per caso rinominando/aggiungendo
/// un campo) — un pattern, non più un caso isolato: dichiarato una volta nel catalogo condiviso (è un
/// fatto sui DOCUMENTI, non su un singolo prodotto — <c>comune/documenti.yaml</c>), risolto da
/// <c>ConsolidamentoPratica</c> in un campo di contesto in più con <see cref="Nome"/>. I campi dei
/// documenti non vengono mai rinominati: servono al proprio nome sia all'estrazione (guidata dallo
/// schema) sia all'audit (l'evidenza deve poter dire "ImportoTotaleCredito sul SECCI", non un nome
/// inventato da noi) — <see cref="Nome"/> è un campo AGGIUNTIVO nel contesto, mai un sostituto.
/// </summary>
/// <param name="Id">Identificativo del concetto nel catalogo (kebab-case, come <c>documenti[].id</c>).</param>
/// <param name="Nome">Il nome logico usato nel contesto delle espressioni e nei confronti — per convenzione mai lo stesso nome di un campo reale di documento (non verificato da una regola dedicata: chi aggiunge un concetto sceglie un nome che non collide, stesso onere già in vigore per due campi reali con lo stesso nome su documenti diversi, V24).</param>
/// <param name="Da">L'elenco degli alias — un documento compare al più una volta.</param>
public sealed record ConcettoCanonico(string Id, string Nome, IReadOnlyList<AliasConcetto> Da);
