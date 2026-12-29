using System.Text.Json;
using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Tests.Infrastructure;

/// <summary>
/// Stessa tecnica di <c>OrchestratoreIstruttoriaParitaTests</c> (Cqs): l'estrattore non legge mai il
/// contenuto vero del documento, legge la ground truth (<c>&lt;NomePascal&gt;.gt.json</c>) dalla
/// cartella del fascicolo — il "contenuto" caricato dal test è solo un marcatore testuale che porta
/// quella cartella (vedi <see cref="FabbricaTest.ScriviMarcatoreCartellaAsync"/>).
/// </summary>
public sealed class GroundTruthEstrattoreFactory : IEstrattoreFactory
{
    public IDefinizioneDocumentExtractor Crea(DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente) =>
        new GroundTruthDefinizioneDocumentExtractor(definizione);

    private sealed class GroundTruthDefinizioneDocumentExtractor(DefinizioneFascicolo definizione) : IDefinizioneDocumentExtractor
    {
        public async Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
        {
            using var lettore = new StreamReader(contenuto, System.Text.Encoding.UTF8, leaveOpen: false);
            var cartella = await lettore.ReadToEndAsync(ct);

            var nomePascal = string.Concat(documentoId.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            var percorsoGt = Path.Combine(cartella, $"{nomePascal}.gt.json");
            var valoriGrezzi = LeggiGroundTruth(percorsoGt);
            return valoriGrezzi.Select(kv => MappaCampoDaGroundTruth(kv.Key, kv.Value, documentoId, definizione)).ToList();
        }
    }

    private static Dictionary<string, string?> LeggiGroundTruth(string percorso)
    {
        if (!File.Exists(percorso))
            return [];
        using var documento = JsonDocument.Parse(File.ReadAllText(percorso));
        var risultato = new Dictionary<string, string?>();
        foreach (var proprieta in documento.RootElement.EnumerateObject())
        {
            risultato[proprieta.Name] = proprieta.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => proprieta.Value.GetString(),
                JsonValueKind.Number => proprieta.Value.GetRawText(),
                JsonValueKind.True or JsonValueKind.False => proprieta.Value.GetRawText(),
                _ => proprieta.Value.GetRawText(),
            };
        }
        return risultato;
    }

    private static CampoEstrattoGenerico MappaCampoDaGroundTruth(string nome, string? valore, string documentoId, DefinizioneFascicolo definizione)
    {
        if (valore is null)
            return new CampoEstrattoGenerico(nome, null, 0, new Provenienza(documentoId, null, null), null, StatoCampo.Assente);

        var stato = StatoCampo.Presente;
        string? gravitaValidatore = null;
        string? nota = null;
        var validatore = definizione.Validatori.FirstOrDefault(v => v.Campo == nome);
        if (validatore is not null)
        {
            var esito = ValidatoriFormali.Valida(validatore.Tipo, valore);
            if (!esito.Valido)
            {
                gravitaValidatore = validatore.Gravita;
                nota = esito.Motivo;
                stato = InstradamentoEsito.Instrada(validatore.Gravita, statoForte: true) switch
                {
                    CanaleEsito.Blocca => StatoCampo.FormatoNonValido,
                    CanaleEsito.Segnala => StatoCampo.DaVerificare,
                    _ => StatoCampo.Presente,
                };
            }
        }

        return new CampoEstrattoGenerico(nome, valore, 1.0, new Provenienza(documentoId, null, valore), nota, stato, gravitaValidatore);
    }
}
