using System.Security.Cryptography;
using System.Text;

namespace GECO.Omni.Audit;

/// <summary>
/// La logica di hash della catena di audit, <b>condivisa</b> fra le implementazioni (SQLite, Mongo)
/// così che la catena sia identica ovunque e quindi <b>migrabile</b>: lo stesso evento produce lo
/// stesso <see cref="AuditEvent.Hash"/> qualunque sia lo storage. Vive in Abstractions, non in
/// un'implementazione, esattamente per questo — se vivesse in una, l'altra calcolerebbe hash diversi
/// e una migrazione non verificherebbe.
/// </summary>
public static class AuditHashChain
{
    /// <summary>Hash "genesi" usato come <see cref="AuditEvent.PrevHash"/> del primissimo evento della catena.</summary>
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>
    /// Calcola l'hash di un evento: SHA-256 (hex) della forma canonica di tutti i campi più
    /// <paramref name="prevHash"/>. <b>Deve restare stabile nel tempo e identica fra implementazioni</b>:
    /// cambiarla invaliderebbe tutte le catene esistenti.
    /// </summary>
    public static string Compute(
        string prevHash, string id, DateTime timestamp, string actor, string action, string target,
        string? inputHash, string outcome, string? stateBeforeHash, string? stateAfterHash)
    {
        var canonical = string.Join('|',
            prevHash, id, timestamp.ToString("O"), actor, action, target,
            inputHash ?? "", outcome, stateBeforeHash ?? "", stateAfterHash ?? "");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

    /// <summary>Overload comodo: ricalcola l'hash di un <see cref="AuditEvent"/> dai suoi campi (per la verifica).</summary>
    public static string Compute(AuditEvent e)
        => Compute(e.PrevHash, e.Id, e.Timestamp, e.Actor, e.Action, e.Target,
            e.InputHash, e.Outcome, e.StateBeforeHash, e.StateAfterHash);
}
