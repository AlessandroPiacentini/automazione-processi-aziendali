namespace GECO.Omni.Istruttoria;

/// <summary>Un passaggio ispezionabile di un calcolo di dominio — la UI lo mostra così com'è. Spec §3.5, modellata su <c>IQuotaCedibileCalculator</c> (Cqs.Abstractions).</summary>
public sealed record PassaggioCalcolo(string Nome, string Descrizione, decimal Valore);

/// <summary>Esito di un <see cref="ICalcoloDominio"/>: le uscite nominate + i passaggi che le hanno prodotte. Spec §3.5.</summary>
public sealed record RisultatoCalcolo(
    IReadOnlyDictionary<string, decimal> Uscite,
    IReadOnlyList<PassaggioCalcolo> Passaggi,
    string? Motivo = null);

/// <summary>
/// Porta generica per un calcolo di dominio (es. quota cedibile) referenziabile da <c>CalcoloConfig.Riferimento</c>.
/// Modellata sulla forma reale di <c>IQuotaCedibileCalculator</c> (Cqs.Abstractions) invece di
/// inventarne una nuova — spec §3.5. Un'implementazione concreta in <c>Cqs.Core</c> (Fase 3.5) adatta
/// <c>QuotaCedibileCalculator</c> esistente con un wrapper, senza riscriverlo.
/// </summary>
public interface ICalcoloDominio
{
    /// <summary>L'id stabile del calcolo (deve combaciare con <c>CalcoloConfig.Id</c> nella definizione che lo referenzia).</summary>
    string Id { get; }

    /// <summary>Esegue il calcolo sugli input consolidati della pratica e sui parametri dichiarati in <c>CalcoloConfig.Parametri</c>.</summary>
    RisultatoCalcolo Esegui(
        IReadOnlyDictionary<string, decimal?> input,
        IReadOnlyDictionary<string, object?> parametri);
}
