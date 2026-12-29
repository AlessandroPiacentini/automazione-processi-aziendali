using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Il manifest di un agente (doc 05 §1), nella forma validata da <c>docs/workforce/schemas/agent.schema.json</c>.</summary>
public sealed partial class AgentManifest
{
    /// <summary>Versione dello schema (<c>workforce.geco/v1</c>).</summary>
    [JsonPropertyName("apiVersion")] public string ApiVersion { get; init; } = string.Empty;

    /// <summary>Tipo di documento (<c>Agent</c>).</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>Id (<c>ops.calendario</c>).</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>Versione, incrementata a ogni modifica approvata.</summary>
    [JsonPropertyName("versione")] public int Versione { get; init; } = 1;

    /// <summary>Tenant.</summary>
    [JsonPropertyName("tenant")] public string Tenant { get; init; } = string.Empty;

    /// <summary>Nome leggibile.</summary>
    [JsonPropertyName("nome")] public string Nome { get; init; } = string.Empty;

    /// <summary>Livello (<c>operativo</c>, <c>manager</c>, <c>area_manager</c>, <c>direttore</c>, <c>staff</c>).</summary>
    [JsonPropertyName("livello")] public string Livello { get; init; } = string.Empty;

    /// <summary>Id del responsabile; assente per il direttore (riporta al CEO).</summary>
    [JsonPropertyName("riporta_a")] public string? RiportaA { get; init; }

    /// <summary>Template del CLAUDE.md di ruolo.</summary>
    [JsonPropertyName("ruolo_template")] public string? RuoloTemplate { get; init; }

    /// <summary>Mansione.</summary>
    [JsonPropertyName("mansione")] public string Mansione { get; init; } = string.Empty;

    /// <summary>Regole aggiunte al CLAUDE.md.</summary>
    [JsonPropertyName("istruzioni_extra")] public string? IstruzioniExtra { get; init; }

    /// <summary>Modello.</summary>
    [JsonPropertyName("modello")] public ModelSpec Modello { get; init; } = new();

    /// <summary>Esecuzione.</summary>
    [JsonPropertyName("runtime")] public RuntimeSpec Runtime { get; init; } = new();

    /// <summary>Trigger (<c>bus:task</c>, <c>event:…</c>, <c>{cron: …}</c>).</summary>
    [JsonPropertyName("trigger")] public List<JsonElement> Trigger { get; init; } = [];

    /// <summary>Requisiti sul nodo.</summary>
    [JsonPropertyName("requisiti")] public List<string> Requisiti { get; init; } = [];

    /// <summary>Repository git di cui l'agente riceve un worktree per ogni task (agenti di sviluppo, ADR-013).</summary>
    [JsonPropertyName("spazio_di_lavoro")] public WorkspaceSpec? SpazioDiLavoro { get; init; }

    /// <summary>Preferenze sul nodo.</summary>
    [JsonPropertyName("preferenze_nodo")] public List<string> PreferenzeNodo { get; init; } = [];

    /// <summary>Cosa fare se nessun nodo compatibile è online.</summary>
    [JsonPropertyName("se_offline")] public JsonElement? SeOffline { get; init; }

    /// <summary>Tool.</summary>
    [JsonPropertyName("tool")] public ToolSpec Tool { get; init; } = new();

    /// <summary>Permessi.</summary>
    [JsonPropertyName("permessi")] public PermissionSpec Permessi { get; init; } = new();

    /// <summary>Vero se lavora su input esterni (quarantena obbligatoria).</summary>
    [JsonPropertyName("input_esterni")] public bool InputEsterni { get; init; }

    /// <summary>Agenti con cui può comunicare lateralmente.</summary>
    [JsonPropertyName("relazioni_laterali")] public List<string> RelazioniLaterali { get; init; } = [];

    /// <summary>Budget.</summary>
    [JsonPropertyName("budget")] public BudgetSpec Budget { get; init; } = new();

    /// <summary>Memoria.</summary>
    [JsonPropertyName("memoria")] public MemorySpec? Memoria { get; init; }

    /// <summary>Escalation.</summary>
    [JsonPropertyName("escalation")] public EscalationSpec? Escalation { get; init; }

    /// <summary>KPI.</summary>
    [JsonPropertyName("kpi")] public List<string> Kpi { get; init; } = [];

    /// <summary>Stato nel ciclo di vita.</summary>
    [JsonPropertyName("stato")] public string Stato { get; init; } = "bozza";

    /// <summary>Stato come enum del sistema.</summary>
    public AgentState State => Stato switch
    {
        "prova" => AgentState.Probation,
        "attivo" => AgentState.Active,
        "sospeso" => AgentState.Suspended,
        "licenziato" => AgentState.Retired,
        _ => AgentState.Draft,
    };

    /// <summary>Durata del turno (<c>20m</c>, <c>2h</c>).</summary>
    public TimeSpan TaskTimeout => ParseDuration(Runtime.TimeoutTask) ?? TimeSpan.FromMinutes(20);

    /// <summary>Legge una durata <c>10m</c>, <c>2h</c>, <c>1d</c>; null se non è in quella forma.</summary>
    public static TimeSpan? ParseDuration(string? text)
    {
        if (text is null)
            return null;
        var m = DurationPattern().Match(text);
        if (!m.Success || !long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is <= 0 or > 100_000)
            return null;
        return m.Groups[2].Value switch
        {
            "m" => TimeSpan.FromMinutes(n),
            "h" => TimeSpan.FromHours(n),
            _ => TimeSpan.FromDays(n),
        };
    }

    [GeneratedRegex(@"\A([0-9]+)(m|h|d)\z", RegexOptions.CultureInvariant)]
    private static partial Regex DurationPattern();
}

/// <summary>Modello.</summary>
public sealed class ModelSpec
{
    /// <summary>Modello di base.</summary>
    [JsonPropertyName("default")] public string Default { get; init; } = "sonnet";

    /// <summary>Modello per task complessi.</summary>
    [JsonPropertyName("escalation")] public string? Escalation { get; init; }
}

/// <summary>Esecuzione.</summary>
public sealed class RuntimeSpec
{
    /// <summary><c>task</c> o <c>resident</c>.</summary>
    [JsonPropertyName("modo")] public string Modo { get; init; } = "task";

    /// <summary>Manager «leggero»: interviene solo su escalation.</summary>
    [JsonPropertyName("solo_su_escalation")] public bool SoloSuEscalation { get; init; }

    /// <summary>Turni massimi per task.</summary>
    [JsonPropertyName("max_turni_per_task")] public int MaxTurniPerTask { get; init; } = 30;

    /// <summary>Durata massima del task (<c>20m</c>).</summary>
    [JsonPropertyName("timeout_task")] public string TimeoutTask { get; init; } = "20m";
}

/// <summary>Il repository di un agente di sviluppo.</summary>
public sealed class WorkspaceSpec
{
    /// <summary>Percorso del repository (il worktree di ogni task nasce da qui).</summary>
    [JsonPropertyName("repo")] public string Repo { get; init; } = string.Empty;

    /// <summary>Ramo da cui parte il worktree (default: <c>HEAD</c>).</summary>
    [JsonPropertyName("ramo_base")] public string RamoBase { get; init; } = "HEAD";
}

/// <summary>Tool.</summary>
public sealed class ToolSpec
{
    /// <summary>Server MCP caricati.</summary>
    [JsonPropertyName("mcp")] public List<string> Mcp { get; init; } = [];

    /// <summary>Connettori claude.ai abilitati.</summary>
    [JsonPropertyName("connettori_claude_ai")] public List<string> ConnettoriClaudeAi { get; init; } = [];

    /// <summary><c>false</c> o <c>{domini, profilo}</c>.</summary>
    [JsonPropertyName("browser")] public JsonElement? Browser { get; init; }

    /// <summary>Ricerca web.</summary>
    [JsonPropertyName("web_search")] public bool WebSearch { get; init; }

    /// <summary>Tool sui file (<c>Read</c>, <c>Write</c>, <c>Edit</c>, <c>Glob</c>, <c>Grep</c>): sempre confinati nella cartella di lavoro dal PolicyEngine (ADR-013).</summary>
    [JsonPropertyName("file_system")] public bool FileSystem { get; init; }

    /// <summary><c>false</c> o <c>{consentiti}</c>.</summary>
    [JsonPropertyName("bash")] public JsonElement? Bash { get; init; }

    /// <summary>Skill assegnate.</summary>
    [JsonPropertyName("skill")] public List<string> Skill { get; init; } = [];
}

/// <summary>Le tre liste dei permessi.</summary>
public sealed class PermissionSpec
{
    /// <summary>Consentiti.</summary>
    [JsonPropertyName("consentiti")] public List<string> Consentiti { get; init; } = [];

    /// <summary>Con approvazione.</summary>
    [JsonPropertyName("approvazione")] public List<string> Approvazione { get; init; } = [];

    /// <summary>Vietati.</summary>
    [JsonPropertyName("vietati")] public List<string> Vietati { get; init; } = [];
}

/// <summary>Budget.</summary>
public sealed class BudgetSpec
{
    /// <summary>Tetto giornaliero di token.</summary>
    [JsonPropertyName("token_giorno")] public long TokenGiorno { get; init; }

    /// <summary><c>bassa</c>, <c>normale</c>, <c>alta</c>.</summary>
    [JsonPropertyName("priorita")] public string Priorita { get; init; } = "normale";
}

/// <summary>Memoria.</summary>
public sealed class MemorySpec
{
    /// <summary>Ambiti.</summary>
    [JsonPropertyName("scope")] public List<string> Scope { get; init; } = [];

    /// <summary>Se produce lezioni.</summary>
    [JsonPropertyName("lezioni")] public bool Lezioni { get; init; } = true;
}

/// <summary>Escalation.</summary>
public sealed class EscalationSpec
{
    /// <summary>Timeout prima di salire di livello.</summary>
    [JsonPropertyName("timeout")] public string? Timeout { get; init; }
}

/// <summary>Un trigger a orario di un agente: quando (cron, nel fuso del CEO) e cosa fargli fare.</summary>
/// <param name="Expression">Espressione cron a 5 campi.</param>
/// <param name="Task">Il compito che l'agente riceve a quell'ora.</param>
public sealed record CronTrigger(string Expression, string Task);

/// <summary>Estensioni di lettura dei trigger di un manifest.</summary>
public static class AgentManifestTriggers
{
    /// <summary>I trigger a orario dichiarati (<c>{ cron, compito }</c>).</summary>
    public static IReadOnlyList<CronTrigger> CronTriggers(this AgentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var list = new List<CronTrigger>();
        foreach (var t in manifest.Trigger)
        {
            if (t.ValueKind == JsonValueKind.Object && t.TryGetProperty("cron", out var cron) && cron.ValueKind == JsonValueKind.String)
                list.Add(new CronTrigger(cron.GetString()!, t.TryGetProperty("compito", out var task) && task.ValueKind == JsonValueKind.String ? task.GetString()! : string.Empty));
        }
        return list;
    }
}
