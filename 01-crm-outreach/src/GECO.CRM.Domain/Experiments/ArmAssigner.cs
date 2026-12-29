using System.Security.Cryptography;
using System.Text;

namespace GECO.CRM.Domain.Experiments;

/// <summary>
/// Assegnazione deterministica del braccio champion/challenger a un contatto:
/// hash(contactId + templateKey) % numeroBracci. Deterministica (non casuale) per due motivi: (a) è
/// riproducibile in fase di analisi, (b) un contatto non cambia braccio tra il primo tocco e il
/// follow-up (l'insieme dei bracci attivi per una TemplateKey normalmente non cambia nel mezzo di
/// una sequenza di follow-up).
/// </summary>
public static class ArmAssigner
{
    public static string Assign(Guid contactId, string templateKey, IReadOnlyList<string> arms)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        if (arms.Count == 0)
        {
            throw new ArgumentException("Serve almeno un braccio attivo per assegnare un contatto.", nameof(arms));
        }
        if (arms.Count == 1)
        {
            return arms[0];
        }

        // Ordine stabile (non l'ordine di inserimento, che può variare) — indispensabile perché lo
        // stesso insieme di bracci deve produrre sempre lo stesso indice per lo stesso contatto.
        var ordered = arms.OrderBy(a => a, StringComparer.Ordinal).ToList();
        var hash = ComputeHash(contactId, templateKey);
        var index = (int)(hash % (uint)ordered.Count);
        return ordered[index];
    }

    private static uint ComputeHash(Guid contactId, string templateKey)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{contactId:N}:{templateKey}"));
        return BitConverter.ToUInt32(bytes, 0);
    }
}
