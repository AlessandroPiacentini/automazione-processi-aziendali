using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GECO.CRM.Domain.Validation;

/// <summary>
/// Calcolo dell'hash di una <see cref="Entities.AgentDecision"/>. Il <c>Reasoning</c> entra nella catena di proposito — è il campo più prezioso
/// dell'audit: lasciarlo fuori lo renderebbe manomettibile senza rilevazione. Separatori "|"
/// espliciti per evitare collisioni da concatenazione ambigua; <see cref="CultureInfo.InvariantCulture"/>
/// su <c>Confidence</c> perché una virgola decimale al posto del punto cambierebbe l'hash a seconda
/// del locale del container.
/// <para>
/// Il timestamp entra nella catena come <see cref="DateTime.Ticks"/>, non come stringa formattata
/// ("O"/round-trip): EF Core + SQLite non preserva <see cref="DateTimeKind"/> al round-trip (una
/// colonna TEXT letta torna sempre Unspecified, anche se scritta Utc) — <c>ToString("O")</c> include
/// il suffisso "Z" solo per Kind=Utc, quindi la stessa decisione produceva due stringhe diverse (e
/// quindi due hash diversi) prima e dopo un giro su disco, facendo scattare falsi positivi di
/// manomissione in <c>VerifyChainAsync</c> — bug reale trovato nei test con ≥20 decisioni
/// (con poche righe la finestra per notare la differenza semplicemente non si materializzava in una
/// verifica). I tick sono un long, indipendenti da Kind e dal formato di stampa.
/// </para>
/// </summary>
public static class DecisionHasher
{
    public static string ComputeHash(
        string prevHash, DateTime timestamp, string decisionType, string target, string chosen, string reasoning,
        string? alternativesJson, string? sourcesJson, string? assumptions, double confidence, string playbookVersion,
        string inputHash, string stateBeforeHash, string stateAfterHash)
    {
        var payload = string.Join(
            '|',
            prevHash,
            timestamp.Ticks.ToString(CultureInfo.InvariantCulture),
            decisionType,
            target,
            chosen,
            reasoning,
            alternativesJson ?? string.Empty,
            sourcesJson ?? string.Empty,
            assumptions ?? string.Empty,
            confidence.ToString("R", CultureInfo.InvariantCulture),
            playbookVersion,
            inputHash,
            stateBeforeHash,
            stateAfterHash);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(bytes);
    }
}
