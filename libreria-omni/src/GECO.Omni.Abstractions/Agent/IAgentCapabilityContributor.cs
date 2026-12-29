using System.Text;

namespace GECO.Omni.Abstractions;

/// <summary>
/// Contribuisce una capacità tecnologica specifica all'orchestratore agentico.
/// Ogni libreria derivata (Mongo, Redis, SqlServer, …) registra uno o più contributor.
/// </summary>
public interface IAgentCapabilityContributor
{
    /// <summary>True quando questa capacità è abilitata (sezione di config presente e valida).</summary>
    bool IsEnabled { get; }

    /// <summary>Numero di tool contribuiti quando abilitato.</summary>
    int ToolCount { get; }

    /// <summary>
    /// Nomi dei <see cref="IAgentTool.ToolName"/> a cui questo contributor è associato.
    /// Usato dall'orchestratore per includere il contributor solo se il profilo ha selezionato
    /// almeno uno dei tool associati. Restituire lista vuota (default) per contributor
    /// non vincolati a tool specifici — verranno sempre inclusi.
    /// </summary>
    IReadOnlyList<string> AssociatedToolNames => [];

    /// <summary>
    /// Aggiunge le descrizioni dei tool alla sezione tool list del system prompt.
    /// <paramref name="toolIndex"/> è il contatore 1-based; incrementarlo per ogni tool aggiunto.
    /// </summary>
    void BuildToolListSection(StringBuilder sb, ref int toolIndex);

    /// <summary>
    /// Aggiunge la sezione schema/contesto (lista collezioni, hash, tabelle, ecc.)
    /// al system prompt. Chiamato dopo tutte le descrizioni dei tool.
    /// </summary>
    void BuildContextSection(StringBuilder sb);
}
