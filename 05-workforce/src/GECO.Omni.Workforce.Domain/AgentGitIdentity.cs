namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// L'identità con cui gli agenti firmano i loro commit. Senza, git userebbe quella globale della macchina, cioè il nome del CEO: un commit dell'agente non si distinguerebbe da uno suo.
/// Le variabili <c>GIT_AUTHOR_*</c> e <c>GIT_COMMITTER_*</c> hanno la precedenza sulla configurazione e il processo di Claude Code le eredita dall'host.
/// Non si può cambiare dall'agente: <c>git config</c> non è fra i comandi ammessi (ADR-013) e le variabili d'ambiente le imposta l'host.
/// </summary>
public static class AgentGitIdentity
{
    /// <summary>Nome di default.</summary>
    public const string DefaultName = "GECO Workforce (agente)";

    /// <summary>Email di default (un indirizzo che non esiste: un commit dell'agente non deve poter essere attribuito a una persona).</summary>
    public const string DefaultEmail = "workforce@invalid";

    private static readonly string[] Variables = ["GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_COMMITTER_NAME", "GIT_COMMITTER_EMAIL"];

    /// <summary>Imposta l'identità nel processo corrente (e quindi in ciò che avvia).</summary>
    public static void Apply(string? name = null, string? email = null)
    {
        var n = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();
        var e = string.IsNullOrWhiteSpace(email) ? DefaultEmail : email.Trim();
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", n);
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", n);
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", e);
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", e);
    }

    /// <summary>I valori correnti delle quattro variabili (per ripristinarli: i test condividono il processo).</summary>
    public static IReadOnlyDictionary<string, string?> Snapshot() => Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);

    /// <summary>Ripristina uno <see cref="Snapshot"/>.</summary>
    public static void Restore(IReadOnlyDictionary<string, string?> snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        foreach (var (name, value) in snapshot)
            Environment.SetEnvironmentVariable(name, value);
    }
}
