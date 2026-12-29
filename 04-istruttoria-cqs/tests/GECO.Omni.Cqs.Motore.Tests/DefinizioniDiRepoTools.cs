using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using GECO.Omni.Istruttoria.Core.Definizioni;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Carica <c>cqs.yaml</c> reale (catalogo + policy cliente) — unico punto che i test di questo progetto
/// devono chiamare per la definizione CQS vera, invece di ognuno duplicare lo stesso blocco
/// catalogo+policy+definizione (4 copie quasi identiche prima di questo file). Punto Policy Cliente
///: da quando <c>cqs.yaml</c> referenzia
/// <c>tolleranza_relativa_policy</c>, caricarlo senza una policy risolta fa fallire V37 — stessa
/// disciplina "fallire rumorosamente" del resto del meccanismo, non un default silenzioso nemmeno qui
/// nei test.
/// </summary>
internal static class DefinizioniDiRepoTools
{
    private static readonly Lazy<Catalogo> Catalogo = new(() =>
    {
        var yaml = File.ReadAllText(RepoRootTools.Combina("data", "definizioni", "comune", "documenti.yaml"));
        var esito = new CatalogoLoader().CaricaDaTesto(yaml, "documenti.yaml");
        if (!esito.Validazione.Valida)
            throw new InvalidOperationException("Catalogo condiviso non valido: " + string.Join("; ", esito.Validazione.Errori.Select(e => e.Messaggio)));
        return esito.Catalogo!;
    });

    private static readonly Lazy<DefinizioneFascicolo> CqsDefinizione = new(() =>
    {
        var loader = new DefinizioneLoader();
        var cqsYaml = File.ReadAllText(RepoRootTools.Combina("data", "definizioni", "prodotti", "cqs.yaml"));

        var manopoleProdotto = loader.EstraiManopolePolicyProdotto(cqsYaml);
        var manopoleAmmesse = Catalogo.Value.PolicyClienteComune.Concat(manopoleProdotto).ToList();
        var policyYaml = File.ReadAllText(RepoRootTools.Combina("data", "policy", "cqs.yaml"));
        var policyEsito = new PolicyClienteLoader().CaricaDaTesto(policyYaml, "cqs.yaml", "cqs", manopoleAmmesse);
        if (!policyEsito.Validazione.Valida)
            throw new InvalidOperationException("Policy cliente 'cqs' non valida: " + string.Join("; ", policyEsito.Validazione.Errori.Select(e => e.Messaggio)));

        var esito = loader.CaricaDaTesto(cqsYaml, "cqs.yaml", radiceRepo: RepoRootTools.Trova(), catalogo: Catalogo.Value, policyCliente: policyEsito.Policy);
        if (!esito.Validazione.Valida)
            throw new InvalidOperationException("cqs.yaml non valida: " + string.Join("; ", esito.Validazione.Errori.Select(e => e.Messaggio)));
        return esito.Definizione!;
    });

    /// <summary>La definizione CQS reale, caricata e validata (catalogo + policy cliente inclusi).</summary>
    public static DefinizioneFascicolo Cqs() => CqsDefinizione.Value;
}
