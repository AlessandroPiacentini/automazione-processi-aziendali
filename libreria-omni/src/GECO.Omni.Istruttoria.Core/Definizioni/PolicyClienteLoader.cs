using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>Esito del caricamento di una policy cliente: il modello (best-effort) + l'esito di validazione.</summary>
public sealed record RisultatoPolicyCliente(PolicyClienteRisolta? Policy, RisultatoValidazione Validazione);

/// <summary>
/// Carica e valida un file di Policy Cliente (`ORDINE-LAVORO-PRODOTTO-CQS.md`, Punto Policy Cliente,
/// 31 agosto 2026) — mirror di <see cref="CatalogoLoader"/>/<see cref="DefinizioneLoader"/> (stesso
/// schema di parsing con posizione riga/colonna). Il file del CLIENTE (<c>data/policy/&lt;prodotto&gt;.yaml</c>,
/// mai dentro <c>data/definizioni/</c>) può valorizzare SOLO manopole già dichiarate dal prodotto
/// (<c>manopoleAmmesse</c>, parametro di <see cref="CaricaDaTesto"/> — l'unione di
/// <see cref="Catalogo.PolicyClienteComune"/> e <see cref="DefinizioneFascicolo.PolicyClienteProdotto"/>,
/// assemblata dal chiamante PRIMA di caricare questo file): un nome sconosciuto, un valore fuori
/// dall'intervallo dichiarato, o una manopola obbligatoria assente sono tutti errori di caricamento —
/// mai un'impostazione ignorata in silenzio (stessa disciplina delle regole V di
/// <see cref="DefinizioneValidator"/>, applicata qui a un file diverso, non a un meccanismo diverso).
/// </summary>
public sealed class PolicyClienteLoader
{
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <param name="yaml">Il testo YAML del file di policy del cliente.</param>
    /// <param name="nomeFile">Il nome del file, riportato in ogni <see cref="ErroreDefinizione"/>.</param>
    /// <param name="prodottoAtteso">L'id del prodotto (<c>DefinizioneFascicolo.Id</c>) per cui questa policy deve valere — un file di policy caricato per il prodotto sbagliato è un errore, non un caricamento parziale.</param>
    /// <param name="manopoleAmmesse">L'elenco chiuso di manopole che il prodotto dichiara (comuni + di prodotto) — l'unica fonte di verità su cosa questo file può contenere.</param>
    public RisultatoPolicyCliente CaricaDaTesto(string yaml, string nomeFile, string prodottoAtteso, IReadOnlyList<ManopolaPolicy> manopoleAmmesse)
    {
        YamlMappingNode? radice;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            radice = stream.Documents.Count > 0 ? stream.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (YamlException ex)
        {
            return ErroreSintassi(nomeFile, ex);
        }

        if (radice is null)
        {
            var errore = new ErroreDefinizione(nomeFile, 1, 1, "Il file è vuoto o non contiene una mappa YAML.", "sintassi");
            return new RisultatoPolicyCliente(null, new RisultatoValidazione(false, [errore]));
        }

        PolicyClienteYamlDto dto;
        try
        {
            dto = _deserializer.Deserialize<PolicyClienteYamlDto>(yaml) ?? new PolicyClienteYamlDto();
        }
        catch (YamlException ex)
        {
            return ErroreSintassi(nomeFile, ex);
        }

        var errori = new List<ErroreDefinizione>();

        if (dto.Schema != 1)
            errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "schema").Riga, NodoYaml.Posizione(radice, "schema").Colonna,
                $"Il campo 'schema' deve valere 1, trovato {dto.Schema}.", "VP1"));

        if (dto.Prodotto != prodottoAtteso)
            errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "prodotto").Riga, NodoYaml.Posizione(radice, "prodotto").Colonna,
                $"Questo file di policy dichiara 'prodotto: {dto.Prodotto}', atteso '{prodottoAtteso}' — un file di policy caricato per il prodotto sbagliato non produce mai valori parziali.", "VP2"));

        if (string.IsNullOrWhiteSpace(dto.Versione))
            errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "versione").Riga, NodoYaml.Posizione(radice, "versione").Colonna,
                "Il campo 'versione' è obbligatorio — un'etichetta leggibile (es. \"2026-09 rev.2\") che un revisore riconosce; l'hash da solo prova l'integrità, non l'identità.", "VP3"));

        var manopolePerNome = manopoleAmmesse.ToDictionary(m => m.Nome, m => m);
        var valoriDichiarati = dto.Valori ?? new Dictionary<string, decimal>();

        // VP4 — ogni chiave dichiarata dal cliente deve essere una manopola nota.
        foreach (var nome in valoriDichiarati.Keys)
        {
            if (!manopolePerNome.ContainsKey(nome))
            {
                var pos = NodoYaml.Posizione(radice, "valori", nome);
                var vicino = SuggerisciVicino(nome, manopolePerNome.Keys.ToHashSet());
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                    $"'{nome}' non è una manopola di policy dichiarata da questo prodotto.{vicino}", "VP4"));
            }
        }

        // VP5 — ogni manopola obbligatoria deve essere presente. VP6 — ogni valore dichiarato deve
        // rispettare il proprio intervallo.
        foreach (var manopola in manopoleAmmesse)
        {
            var presente = valoriDichiarati.TryGetValue(manopola.Nome, out var valore);
            if (!presente && manopola.Obbligatoria)
            {
                errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "valori").Riga, NodoYaml.Posizione(radice, "valori").Colonna,
                    $"La manopola obbligatoria '{manopola.Nome}' non è valorizzata in questo file — mai un default silenzioso per una manopola obbligatoria.", "VP5"));
            }
            if (presente)
            {
                if (manopola.IntervalloMin is { } min && valore < min)
                    errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "valori", manopola.Nome).Riga, NodoYaml.Posizione(radice, "valori", manopola.Nome).Colonna,
                        $"'{manopola.Nome}' vale {valore.ToString(CultureInfo.InvariantCulture)}, sotto il minimo ammesso {min.ToString(CultureInfo.InvariantCulture)}.", "VP6"));
                if (manopola.IntervalloMax is { } max && valore > max)
                    errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "valori", manopola.Nome).Riga, NodoYaml.Posizione(radice, "valori", manopola.Nome).Colonna,
                        $"'{manopola.Nome}' vale {valore.ToString(CultureInfo.InvariantCulture)}, sopra il massimo ammesso {max.ToString(CultureInfo.InvariantCulture)}.", "VP6"));
            }
        }

        if (errori.Count > 0)
            return new RisultatoPolicyCliente(null, new RisultatoValidazione(false, errori));

        // Valori finali: dichiarato dal cliente se presente, altrimenti il default del prodotto (una
        // manopola non obbligatoria senza default resta assente dal dizionario finale — nessun
        // consumatore di Tappa A ne ha bisogno senza un default dichiarato).
        var valoriFinali = new Dictionary<string, decimal>();
        foreach (var manopola in manopoleAmmesse)
        {
            if (valoriDichiarati.TryGetValue(manopola.Nome, out var valoreCliente))
                valoriFinali[manopola.Nome] = valoreCliente;
            else if (manopola.Default is { } def)
                valoriFinali[manopola.Nome] = def;
        }

        var hash = CalcolaHash(dto.Prodotto ?? "", dto.Versione ?? "", valoriFinali);
        var policy = new PolicyClienteRisolta(dto.Prodotto ?? "", dto.Versione ?? "", hash, valoriFinali);
        return new RisultatoPolicyCliente(policy, RisultatoValidazione.Successo);
    }

    /// <summary>SHA256 esadecimale del contenuto canonico (prodotto, versione, valori ordinati per nome) — la "versione" a prova di contestazione dietro l'etichetta leggibile.</summary>
    private static string CalcolaHash(string prodotto, string versione, IReadOnlyDictionary<string, decimal> valori)
    {
        var sb = new StringBuilder();
        sb.Append("prodotto=").Append(prodotto).Append('\n');
        sb.Append("versione=").Append(versione).Append('\n');
        foreach (var nome in valori.Keys.OrderBy(n => n, StringComparer.Ordinal))
            sb.Append(nome).Append('=').Append(valori[nome].ToString(CultureInfo.InvariantCulture)).Append('\n');

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static RisultatoPolicyCliente ErroreSintassi(string nomeFile, YamlException ex)
    {
        var errore = new ErroreDefinizione(nomeFile, (int)ex.Start.Line, (int)ex.Start.Column, $"YAML non valido: {ex.Message}", "sintassi");
        return new RisultatoPolicyCliente(null, new RisultatoValidazione(false, [errore]));
    }

    /// <summary>Stesso principio di `DefinizioneValidator.SuggerisciVicino` (distanza di Levenshtein ≤2) — duplicato qui perché quel metodo è privato in un'altra classe, non condiviso.</summary>
    private static string SuggerisciVicino(string valore, IReadOnlySet<string> ammessi)
    {
        var vicino = ammessi
            .Select(a => (Valore: a, Distanza: DistanzaLevenshtein(valore, a)))
            .Where(v => v.Distanza <= 2)
            .OrderBy(v => v.Distanza)
            .Select(v => v.Valore)
            .FirstOrDefault();
        return vicino is null ? "" : $" Forse intendevi '{vicino}'?";
    }

    private static int DistanzaLevenshtein(string a, string b)
    {
        var righe = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) righe[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) righe[0, j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var costo = a[i - 1] == b[j - 1] ? 0 : 1;
                righe[i, j] = Math.Min(Math.Min(righe[i - 1, j] + 1, righe[i, j - 1] + 1), righe[i - 1, j - 1] + costo);
            }
        }
        return righe[a.Length, b.Length];
    }
}

internal sealed class PolicyClienteYamlDto
{
    public int Schema { get; set; }
    public string? Prodotto { get; set; }
    public string? Versione { get; set; }
    public Dictionary<string, decimal>? Valori { get; set; }
}
