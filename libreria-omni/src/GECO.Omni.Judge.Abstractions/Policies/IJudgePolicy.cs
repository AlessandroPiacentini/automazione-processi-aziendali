namespace GECO.Omni.Judge;

/// <summary>
/// Decide cosa fare con un verdetto. Le implementazioni sono registrate come <c>IEnumerable&lt;IJudgePolicy&gt;</c>
/// in DI e valutate in ordine crescente di <see cref="Order"/> dal <c>PolicyStep</c> della pipeline.
/// </summary>
public interface IJudgePolicy
{
    /// <summary>Priorità di valutazione: minore = valutata prima.</summary>
    int Order { get; }

    /// <summary>Valuta il verdetto. Restituisce null se la policy non si applica al caso.</summary>
    Task<PolicyDecision?> EvaluateAsync(Verdict verdict, CancellationToken ct = default);
}
