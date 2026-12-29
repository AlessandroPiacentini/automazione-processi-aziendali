namespace GECO.Omni.Workforce;

/// <summary>La cartella di lavoro di un task di sviluppo: un worktree git su un ramo dedicato.</summary>
/// <param name="Path">Cartella del worktree: è la radice a cui il PolicyEngine confina i tool sui file.</param>
/// <param name="Branch">Ramo del task (<c>workforce/&lt;agente&gt;/&lt;task&gt;</c>).</param>
/// <param name="BaseCommit">Il commit da cui il worktree è partito: il diff si calcola rispetto a questo.</param>
/// <param name="NodeId">Il nodo remoto su cui sta il worktree (<c>null</c> = questo processo).</param>
public sealed record WorkspaceLease(string Path, string Branch, string BaseCommit, string? NodeId = null);

/// <summary>Ciò che l'agente ha cambiato in un worktree.</summary>
/// <param name="HasChanges">Vero se c'è almeno una modifica (committata o no) o un file nuovo.</param>
/// <param name="Summary">Elenco sintetico (<c>git status</c> + <c>diff --stat</c>).</param>
/// <param name="Diff">Il diff, troncato.</param>
/// <param name="Truncated">Vero se il diff è stato troncato.</param>
public sealed record WorkspaceChanges(bool HasChanges, string Summary, string Diff, bool Truncated);

/// <summary>Fornisce agli agenti di sviluppo una cartella di lavoro isolata per ogni task (ADR-013): mai il repository principale.</summary>
public interface IWorkspaceProvider
{
    /// <summary>
    /// Il worktree del task (lo crea se non c'è, lo riprende se il task continua dopo un'approvazione). <paramref name="repoName"/> è un nome logico definito dalla
    /// configurazione del nodo, mai un percorso scritto dall'agente.
    /// </summary>
    ValueTask<WorkspaceLease> PrepareAsync(AgentIdentity agent, string agentDirectory, string repoName, string baseRef, string thread, CancellationToken ct = default, string? nodeId = null);

    /// <summary>Le modifiche del worktree rispetto al commit di partenza.</summary>
    ValueTask<WorkspaceChanges> DescribeChangesAsync(WorkspaceLease lease, CancellationToken ct = default);
}
