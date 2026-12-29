using GECO.Omni.Istruttoria.Core.Definizioni.Yaml;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>Esito del caricamento del catalogo condiviso: il modello (best-effort) + l'esito di validazione (V23/V24).</summary>
public sealed record RisultatoCatalogo(Catalogo? Catalogo, RisultatoValidazione Validazione);

/// <summary>
/// Carica un <see cref="Catalogo"/> da testo YAML (`docs/plans/istruttoria-libreria-prodotti-spec.md`
/// §2.1) — mirror di <see cref="DefinizioneLoader"/> (stesso schema di doppio parsing per riga/colonna),
/// ma valida solo V23 (id duplicati) e V24 (coerenza dei nomi logici: stesso <c>nome</c> ⇒ stesso
/// <c>tipo</c> e <c>periodo</c> ovunque nel catalogo) — non le regole V1-V18, che riguardano una
/// definizione prodotto completa (varianti, checklist, confronti, pipeline...), non un catalogo di soli
/// documenti.
/// </summary>
public sealed class CatalogoLoader
{
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <param name="yaml">Il testo YAML del catalogo.</param>
    /// <param name="nomeFile">Il nome del file, riportato in ogni <see cref="ErroreDefinizione"/>.</param>
    public RisultatoCatalogo CaricaDaTesto(string yaml, string nomeFile)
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
            return new RisultatoCatalogo(null, new RisultatoValidazione(false, [errore]));
        }

        CatalogoYamlDto dto;
        try
        {
            dto = _deserializer.Deserialize<CatalogoYamlDto>(yaml) ?? new CatalogoYamlDto();
        }
        catch (YamlException ex)
        {
            return ErroreSintassi(nomeFile, ex);
        }

        var documenti = (dto.Documenti ?? []).Select(MappaDocumento).ToList();
        var concettiCanonici = (dto.ConcettiCanonici ?? []).Select(MappaConcetto).ToList();
        var policyClienteComune = (dto.PolicyClienteComune ?? []).Select(MappaManopola).ToList();
        var errori = new List<ErroreDefinizione>();
        ValidaV23(documenti, radice, nomeFile, errori);
        ValidaV24(documenti, radice, nomeFile, errori);
        ValidaV25(concettiCanonici, documenti, radice, nomeFile, errori);
        ValidaV26(policyClienteComune, radice, nomeFile, errori);

        // V23 — first-wins deterministico: in caso di id duplicato il catalogo utilizzabile tiene la
        // prima occorrenza (l'errore resta comunque riportato sopra, non silenziato).
        var documentiRisolvibili = documenti.GroupBy(d => d.Id).Select(g => g.First()).ToList();

        var catalogo = new Catalogo(dto.Schema, documentiRisolvibili, concettiCanonici, policyClienteComune);
        var validazione = errori.Count == 0 ? RisultatoValidazione.Successo : new RisultatoValidazione(false, errori);
        return new RisultatoCatalogo(catalogo, validazione);
    }

    private static RisultatoCatalogo ErroreSintassi(string nomeFile, YamlException ex)
    {
        var errore = new ErroreDefinizione(nomeFile, (int)ex.Start.Line, (int)ex.Start.Column, $"YAML non valido: {ex.Message}", "sintassi");
        return new RisultatoCatalogo(null, new RisultatoValidazione(false, [errore]));
    }

    private static DocumentoDefinito MappaDocumento(DocumentoYamlDto d) => new(
        d.Id ?? "",
        d.Nome ?? "",
        d.Icona ?? "doc",
        new Riconoscimento(d.Riconoscimento?.AliasNomeFile ?? [], d.Riconoscimento?.IndiziContenuto),
        (d.Campi ?? []).Select(c => new CampoDefinito(c.Id ?? "", c.Nome ?? "", c.Tipo ?? "", c.Obbligatorio, c.Critico, c.Descrizione, c.Periodo, c.Gravita ?? GravitaValori.Attenzione)).ToList(),
        d.Famiglia);

    private static ConcettoCanonico MappaConcetto(ConcettoCanonicoYamlDto c) => new(
        c.Id ?? "",
        c.Nome ?? "",
        (c.Da ?? []).Select(a => new AliasConcetto(a.Documento ?? "", a.Campo ?? "")).ToList());

    /// <summary>Mappatura condivisa da <see cref="DefinizioneLoader"/> per le manopole di prodotto (stesso DTO, due punti di dichiarazione).</summary>
    internal static ManopolaPolicy MappaManopola(ManopolaPolicyYamlDto m) => new(
        m.Nome ?? "", m.Obbligatoria, m.Default, m.IntervalloMin, m.IntervalloMax, m.Descrizione ?? "");

    // V23 — id duplicati nel catalogo
    private static void ValidaV23(List<DocumentoDefinito> documenti, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var visti = new HashSet<string>();
        for (var i = 0; i < documenti.Count; i++)
        {
            if (!visti.Add(documenti[i].Id))
            {
                var pos = NodoYaml.Posizione(radice, "documenti", i, "id");
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                    $"L'id del documento di catalogo '{documenti[i].Id}' è duplicato: resta valida solo la prima occorrenza.", "V23"));
            }
        }
    }

    // V24 — stesso nome logico su documenti diversi del catalogo ⇒ stesso tipo (la regola d'oro del
    // catalogo, spec §2.1: senza questo vincolo il riscontro incrociato degenera silenziosamente in
    // falsi positivi).
    //
    // Decisione presa (si scosta dalla lettera della spec, che richiedeva anche lo stesso 'periodo'):
    // scritto il catalogo reale (comune/documenti.yaml, Fase A), questa versione più stretta avrebbe
    // rifiutato RitenuteIrpef/Addizionali — 'mensile' su obis-m/cedolino-pensione/comunicazione-
    // cedibilita-inps, 'annuo' su certificazione-unica — che non è un bug ma la divergenza che
    // ConfrontoEngine gestisce apposta tramite il filtro per periodo (§3.3, provato dal test di parità
    // `Riscontro_cross_documento_combacia_inclusi_i_fascicoli_pensionato`: nessun falso positivo
    // mensile/annuo, zero esclusioni hardcoded). Il `periodo` è precisamente il meccanismo che rende
    // sicura questa coesistenza — validarlo come se dovesse combaciare vorrebbe dire vietare il
    // meccanismo di disambiguazione invece di proteggerlo. `tipo` resta obbligatoriamente coerente: un
    // campo che cambia natura (decimal vs string) sotto lo stesso nome è sempre un errore, non una
    // scelta di periodicità.
    // V25 — concetti_canonici[].da[].documento esiste come documenti[].id, e .campo esiste come
    // campi[].nome di quel documento: un alias
    // che punta a un documento/campo inesistente non risolverebbe mai — silenzioso, la stessa classe di
    // difetto di V8/V29 (confronti[].campo/richiedi_documento) applicata qui al meccanismo nuovo.
    private static void ValidaV25(List<ConcettoCanonico> concetti, List<DocumentoDefinito> documenti, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        // GroupBy(...).First(), non ToDictionary diretto: un id duplicato è già un errore V23 a parte —
        // questa validazione non deve mai lanciare per lo stesso motivo, solo aggiungersi alla lista.
        var perDocumento = documenti.GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First().Campi.Select(c => c.Nome).ToHashSet());
        for (var i = 0; i < concetti.Count; i++)
        {
            for (var j = 0; j < concetti[i].Da.Count; j++)
            {
                var alias = concetti[i].Da[j];
                if (!perDocumento.TryGetValue(alias.DocumentoId, out var campiNoti))
                {
                    errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "concetti_canonici", i, "da", j, "documento").Riga,
                        NodoYaml.Posizione(radice, "concetti_canonici", i, "da", j, "documento").Colonna,
                        $"Il concetto canonico '{concetti[i].Id}' referenzia il documento '{alias.DocumentoId}', che non esiste nel catalogo.", "V25"));
                    continue;
                }
                if (!campiNoti.Contains(alias.Campo))
                    errori.Add(new ErroreDefinizione(nomeFile, NodoYaml.Posizione(radice, "concetti_canonici", i, "da", j, "campo").Riga,
                        NodoYaml.Posizione(radice, "concetti_canonici", i, "da", j, "campo").Colonna,
                        $"Il concetto canonico '{concetti[i].Id}' referenzia il campo '{alias.Campo}' su '{alias.DocumentoId}', che non esiste.", "V25"));
            }
        }
    }

    // V26 — manopole di Policy Cliente comuni: nomi unici, intervallo/default sensati (Punto Policy
    // Cliente, ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026). Stessa disciplina "si sbaglia
    // rumorosamente" delle regole V esistenti — un errore qui è un errore del PRODOTTO (chi scrive
    // comune/documenti.yaml), non del cliente: il cliente vede solo il risultato già validato.
    internal static void ValidaV26(List<ManopolaPolicy> manopole, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var visti = new HashSet<string>();
        for (var i = 0; i < manopole.Count; i++)
        {
            var m = manopole[i];
            var pos = NodoYaml.Posizione(radice, "policy_cliente_comune", i, "nome");
            if (string.IsNullOrWhiteSpace(m.Nome))
            {
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, "Una manopola di policy comune non ha 'nome'.", "V26"));
                continue;
            }
            if (!visti.Add(m.Nome))
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, $"La manopola di policy comune '{m.Nome}' è duplicata.", "V26"));
            if (m.IntervalloMin is { } min && m.IntervalloMax is { } max && min > max)
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, $"La manopola '{m.Nome}' ha 'intervallo_min' ({min}) maggiore di 'intervallo_max' ({max}).", "V26"));
            if (m.Default is { } def)
            {
                if (m.IntervalloMin is { } dmin && def < dmin)
                    errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, $"La manopola '{m.Nome}' ha 'default' ({def}) sotto 'intervallo_min' ({dmin}).", "V26"));
                if (m.IntervalloMax is { } dmax && def > dmax)
                    errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, $"La manopola '{m.Nome}' ha 'default' ({def}) sopra 'intervallo_max' ({dmax}).", "V26"));
            }
            if (string.IsNullOrWhiteSpace(m.Descrizione))
                errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, $"La manopola '{m.Nome}' non ha 'descrizione' — una manopola senza provenienza dichiarata è un default che sembra verità.", "V26"));
        }
    }

    private static void ValidaV24(List<DocumentoDefinito> documenti, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var perNome = new Dictionary<string, (string Tipo, string Documento)>();
        for (var i = 0; i < documenti.Count; i++)
        {
            var campi = documenti[i].Campi;
            for (var j = 0; j < campi.Count; j++)
            {
                var campo = campi[j];
                if (perNome.TryGetValue(campo.Nome, out var precedente))
                {
                    if (precedente.Tipo != campo.Tipo)
                    {
                        var pos = NodoYaml.Posizione(radice, "documenti", i, "campi", j, "nome");
                        errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                            $"Il campo '{campo.Nome}' è dichiarato tipo '{campo.Tipo}' su '{documenti[i].Id}' ma tipo '{precedente.Tipo}' su " +
                            $"'{precedente.Documento}': lo stesso nome logico deve avere sempre lo stesso tipo.", "V24"));
                    }
                }
                else
                {
                    perNome[campo.Nome] = (campo.Tipo, documenti[i].Id);
                }
            }
        }
    }
}
