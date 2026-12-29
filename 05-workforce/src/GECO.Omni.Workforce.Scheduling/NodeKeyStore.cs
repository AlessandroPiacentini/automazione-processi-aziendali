using System.Security.Cryptography;
using System.Text;

namespace GECO.Omni.Workforce.Scheduling;

/// <summary>
/// Le chiavi dei nodi (ADR-012). <see cref="Enroll"/> genera una chiave casuale a 256 bit, la mostra <b>una sola volta</b> e conserva solo il suo hash
/// (SHA-256) in <c>nodes/&lt;id&gt;.key</c>: chi legge il file non può farsi passare per il nodo. Il controllo è a tempo costante. Un nodo senza chiave non si autentica,
/// e la chiave di un nodo non vale per un altro. Una chiave si revoca togliendo il file (<see cref="Revoke"/>).
/// </summary>
public sealed class NodeKeyStore
{
    private readonly string _directory;

    /// <summary>Usa la cartella indicata (creata se manca).</summary>
    public NodeKeyStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Genera (o sostituisce) la chiave del nodo e la restituisce in chiaro: non sarà più recuperabile.</summary>
    public string Enroll(string nodeId)
    {
        var file = FileFor(nodeId);
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(file, Hash(key));
        return key;
    }

    /// <summary>Vero se la chiave è quella del nodo.</summary>
    public bool Authenticate(string nodeId, string? presentedKey)
    {
        if (string.IsNullOrEmpty(presentedKey) || !IsValidId(nodeId))
            return false;
        var file = FileFor(nodeId);
        if (!File.Exists(file))
            return false;
        var expected = Encoding.ASCII.GetBytes(File.ReadAllText(file).Trim());
        var actual = Encoding.ASCII.GetBytes(Hash(presentedKey));
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>Revoca la chiave: il nodo non si autentica più.</summary>
    public void Revoke(string nodeId)
    {
        var file = FileFor(nodeId);
        if (File.Exists(file))
            File.Delete(file);
    }

    private string FileFor(string nodeId)
    {
        if (!IsValidId(nodeId))
            throw new ArgumentException($"Id nodo non valido: '{nodeId}'.", nameof(nodeId));
        return Path.Combine(_directory, nodeId + ".key");
    }

    // Lo stesso formato dello schema (node.<a-z0-9->): niente separatori di percorso.
    private static bool IsValidId(string id) =>
        id.StartsWith("node.", StringComparison.Ordinal) && id.Length is > 5 and <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '.');

    private static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
