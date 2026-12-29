using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

/// <summary>Coda consumata dal Worker. Accodare non invia mai: solo il Worker esegue invii reali.</summary>
public interface ISendJobQueue
{
    /// <summary>Wrapper sottile su <see cref="EnqueueIdempotentAsync"/> che scarta il booleano — contratto invariato: nessuna firma esistente si rompe.</summary>
    Task EnqueueAsync(SendJob job, CancellationToken cancellationToken = default);

    /// <summary>
    /// G12: se <see cref="SendJob.IdempotencyKey"/> è valorizzata e già presente, non crea un
    /// secondo record — restituisce l'esistente con <c>Created = false</c>, mai un'eccezione. Persiste
    /// subito (SaveChanges interno, come <c>IAgentDecisionRepository.AppendAsync</c>): la garanzia di
    /// idempotenza richiede una risposta autorevole dal DB, non differibile a un UnitOfWork esterno.
    /// Senza chiave (null), si comporta come un semplice accodamento: nessun controllo, nessun salvataggio
    /// automatico.
    /// </summary>
    Task<(SendJob Job, bool Created)> EnqueueIdempotentAsync(SendJob job, CancellationToken cancellationToken = default);

    Task<SendJob?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Job in coda, pronti (ScheduledAt raggiunto), ordinati per ScheduledAt — al più maxCount.</summary>
    Task<IReadOnlyList<SendJob>> GetPendingAsync(int maxCount, CancellationToken cancellationToken = default);

    /// <summary>Quanti invii sono già andati a buon fine da <paramref name="sinceUtc"/> — usato per il tetto giornaliero di warm-up.</summary>
    Task<int> CountSentSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Job più recenti (qualsiasi stato), più recenti per primi — per la pagina Coda invii.</summary>
    Task<IReadOnlyList<SendJob>> GetRecentAsync(int maxCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Quanti tentativi di invio reale (non bloccati da un guard-rail: solo Inviata o Fallita
    /// per un errore SMTP effettivo, marcato dal Worker col prefisso "SMTP: ") sono falliti di fila,
    /// a partire dal più recente. Un invio riuscito interrompe il conteggio.
    /// </summary>
    Task<int> GetConsecutiveSmtpFailureCountAsync(CancellationToken cancellationToken = default);
}
