using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Carica una definizione da <c>data/definizioni/prodotti/{id}.yaml</c> insieme al catalogo condiviso
/// (<c>data/definizioni/comune/documenti.yaml</c>, docs/plans/istruttoria-libreria-prodotti-spec.md
/// Fase A) — unico punto che i test di parità devono chiamare, invece di ognuno costruire un
/// <see cref="DefinizioneLoader"/> spaiato senza catalogo (che farebbe fallire ogni voce <c>usa:</c>).
/// </summary>
internal static class DefinizioniDiRepo
{
    private static readonly Lazy<Catalogo> Catalogo = new(() =>
    {
        var yaml = File.ReadAllText(RepoRoot.Combina("data", "definizioni", "comune", "documenti.yaml"));
        var esito = new CatalogoLoader().CaricaDaTesto(yaml, "documenti.yaml");
        if (!esito.Validazione.Valida)
            throw new InvalidOperationException("Catalogo condiviso non valido: " + string.Join("; ", esito.Validazione.Errori.Select(e => e.Messaggio)));
        return esito.Catalogo!;
    });

    /// <summary>Testo YAML grezzo di una definizione prodotto (per i test che validano direttamente il testo).</summary>
    public static string Yaml(string id) => File.ReadAllText(RepoRoot.Combina("data", "definizioni", "prodotti", $"{id}.yaml"));

    /// <summary>
    /// Punto Policy Cliente — la policy
    /// cliente risolta per <paramref name="id"/>, se <c>data/policy/{id}.yaml</c> esiste; <c>null</c>
    /// altrimenti (nessun errore: solo un prodotto che referenzia davvero una manopola ne ha bisogno).
    /// </summary>
    private static PolicyClienteRisolta? Policy(string id, string yaml)
    {
        var percorsoPolicy = RepoRoot.Combina("data", "policy", $"{id}.yaml");
        if (!File.Exists(percorsoPolicy))
            return null;

        var manopoleProdotto = new DefinizioneLoader().EstraiManopolePolicyProdotto(yaml);
        var manopoleAmmesse = Catalogo.Value.PolicyClienteComune.Concat(manopoleProdotto).ToList();
        var policyYaml = File.ReadAllText(percorsoPolicy);
        var esito = new PolicyClienteLoader().CaricaDaTesto(policyYaml, $"{id}.yaml", id, manopoleAmmesse);
        if (!esito.Validazione.Valida)
            throw new InvalidOperationException($"Policy cliente '{id}' non valida: " + string.Join("; ", esito.Validazione.Errori.Select(e => e.Messaggio)));
        return esito.Policy;
    }

    /// <summary>Carica e valida una definizione prodotto, catalogo e policy cliente già risolti.</summary>
    public static RisultatoCaricamento Carica(string id)
    {
        var yaml = Yaml(id);
        return new DefinizioneLoader().CaricaDaTesto(yaml, $"{id}.yaml", radiceRepo: RepoRoot.Trova(), catalogo: Catalogo.Value, policyCliente: Policy(id, yaml));
    }
}
