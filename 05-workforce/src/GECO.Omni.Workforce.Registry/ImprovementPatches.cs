using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>
/// Le uniche modifiche che il ciclo di self-improvement può proporre a un agente (doc 11 §3, nucleo immutabile): quattro operazioni strette. Budget, permessi vietati, gerarchia, tenant, livello,
/// trigger e tutto il resto non sono raggiungibili da qui: non perché un controllo lo vieti, ma perché l'operazione non esiste.
/// </summary>
public enum PatchKind
{
    /// <summary>Aggiunge una riga alle <c>istruzioni_extra</c> (lezione).</summary>
    AddInstruction,

    /// <summary>Cambia il modello di base (haiku, sonnet, opus).</summary>
    SetModel,

    /// <summary>Sposta una capability da «con approvazione» a «consentiti» (scala di fiducia): mai una capability critica.</summary>
    PromoteCapability,

    /// <summary>Sposta una capability da «consentiti» a «con approvazione» (retrocessione).</summary>
    DemoteCapability,
}

/// <summary>Un'operazione di una patch.</summary>
/// <param name="Kind">Il tipo.</param>
/// <param name="Value">Il testo, il modello o la capability.</param>
public sealed record PatchOp(PatchKind Kind, string Value);

/// <summary>Una modifica proposta a un agente.</summary>
/// <param name="ProposalId">La proposta da cui nasce.</param>
/// <param name="Tenant">Il tenant.</param>
/// <param name="AgentId">L'agente.</param>
/// <param name="Ops">Le operazioni, in ordine.</param>
public sealed record ImprovementPatch(string ProposalId, string Tenant, string AgentId, IReadOnlyList<PatchOp> Ops)
{
    /// <summary>Vero se la patch dà all'agente più potere di prima (richiede un ✅ separato ed esplicito).</summary>
    public bool IncreasesPrivileges => Ops.Any(o => o.Kind == PatchKind.PromoteCapability);
}

/// <summary>Una patch applicata e la sua storia.</summary>
/// <param name="Patch">La patch.</param>
/// <param name="VersionBefore">La versione del manifest prima.</param>
/// <param name="VersionAfter">Dopo.</param>
/// <param name="At">Quando è stata applicata.</param>
/// <param name="Active">Se è ancora in vigore.</param>
/// <param name="RolledBackAt">Quando è stata annullata.</param>
/// <param name="RollbackReason">Perché.</param>
public sealed record AppliedPatch(ImprovementPatch Patch, int VersionBefore, int VersionAfter, DateTimeOffset At, bool Active = true, DateTimeOffset? RolledBackAt = null, string? RollbackReason = null);

/// <summary>Applica le patch a un manifest e controlla che restino dentro i limiti.</summary>
public static class ManifestPatcher
{
    /// <summary>Le righe di istruzioni extra non superano questa lunghezza complessiva.</summary>
    public const int MaxInstructionsChars = 4000;

    private static readonly string[] Models = ["haiku", "sonnet", "opus"];

    /// <summary>Il manifest dopo la patch (con la versione incrementata), o gli errori.</summary>
    /// <param name="manifest">Il manifest di oggi.</param>
    /// <param name="patch">La patch.</param>
    /// <param name="catalog">Il catalogo dei permessi.</param>
    public static (AgentManifest? Manifest, IReadOnlyList<string> Errors) Apply(AgentManifest manifest, ImprovementPatch patch, CapabilityCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(catalog);
        var errors = new List<string>();
        if (patch.Ops.Count is 0 or > 5)
            return (null, ["Una patch ha da 1 a 5 operazioni."]);

        var node = JsonSerializer.SerializeToNode(manifest)!.AsObject();
        foreach (var op in patch.Ops)
        {
            switch (op.Kind)
            {
                case PatchKind.AddInstruction:
                    AddInstruction(node, op.Value, errors);
                    break;
                case PatchKind.SetModel:
                    if (!Models.Contains(op.Value, StringComparer.Ordinal))
                        errors.Add($"Modello non ammesso: «{op.Value}».");
                    else
                        node["modello"]!["default"] = op.Value;
                    break;
                case PatchKind.PromoteCapability:
                    Move(node, op.Value, from: "approvazione", to: "consentiti", catalog, promote: true, errors);
                    break;
                case PatchKind.DemoteCapability:
                    Move(node, op.Value, from: "consentiti", to: "approvazione", catalog, promote: false, errors);
                    break;
                default:
                    errors.Add("Operazione sconosciuta.");
                    break;
            }
        }
        if (errors.Count > 0)
            return (null, errors);
        node["versione"] = manifest.Versione + 1;
        return (node.Deserialize<AgentManifest>(), []);
    }

    private static void AddInstruction(JsonObject node, string text, List<string> errors)
    {
        var line = text.Trim();
        if (line.Length is < 10 or > 300 || line.Contains('\n', StringComparison.Ordinal) || line.Contains('\r', StringComparison.Ordinal))
        {
            errors.Add("Una lezione è una riga di 10–300 caratteri.");
            return;
        }
        if (SecretRedactor.Redact(line) != line)
        {
            errors.Add("La lezione contiene qualcosa che sembra un segreto.");
            return;
        }
        var current = node["istruzioni_extra"]?.GetValue<string>() ?? string.Empty;
        if (current.Contains(line, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("La lezione è già nelle istruzioni.");
            return;
        }
        var updated = (current.TrimEnd() + "\n- " + line).TrimStart('\n');
        if (updated.Length > MaxInstructionsChars)
        {
            errors.Add("Le istruzioni extra hanno raggiunto il limite: serve una revisione, non un'altra riga.");
            return;
        }
        node["istruzioni_extra"] = updated;
    }

    private static void Move(JsonObject node, string capability, string from, string to, CapabilityCatalog catalog, bool promote, List<string> errors)
    {
        var permissions = node["permessi"]!.AsObject();
        var source = permissions[from]!.AsArray();
        var target = permissions[to]!.AsArray();
        var found = source.FirstOrDefault(n => n!.GetValue<string>() == capability);
        if (found is null)
        {
            errors.Add($"«{capability}» non è fra le capability «{(from == "approvazione" ? "con approvazione" : "consentite")}» dell'agente.");
            return;
        }
        var definition = catalog.Capabilities.FirstOrDefault(c => c.Name == capability);
        if (definition is null)
        {
            errors.Add($"Capability sconosciuta: «{capability}».");
            return;
        }
        if (promote && definition.Risk == CapabilityRisk.Critical)
        {
            errors.Add($"«{capability}» è critica: non si promuove mai, chiede sempre il CEO.");
            return;
        }
        source.Remove(found);
        if (!target.Any(n => n!.GetValue<string>() == capability))
            target.Add(JsonValue.Create(capability));
    }
}
