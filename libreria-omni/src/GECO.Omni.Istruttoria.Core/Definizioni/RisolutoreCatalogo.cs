using GECO.Omni.Istruttoria.Core.Definizioni.Yaml;
using YamlDotNet.RepresentationModel;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>
/// Risolve la lista <c>documenti:</c> di una definizione prodotto
///: ogni voce è o un riferimento al catalogo
/// condiviso (<c>usa:</c>, con <c>solo_campi</c>/<c>campi_extra</c>/<c>sovrascrivi</c> opzionali) o un
/// documento inline (<c>id:</c>+<c>campi:</c>, come nello schema originale). Passo esplicito fra il DTO
/// deserializzato e <see cref="DefinizioneLoader"/>.Mappa — mai dentro Mappa, che resta una funzione
/// pura senza possibilità di fallire: qui la risoluzione può fallire in 4 modi (V19-V22) e ha bisogno
/// della radice YAML per riportare la posizione di ogni errore.
///
/// <para>
/// <b>Allineamento indice obbligatorio</b>: non riordina, non espande, non elimina voci — ogni regola
/// V1-V18 del validatore naviga <c>documenti[i]</c> per indice (<see cref="NodoYaml"/>). Una voce
/// <c>usa:</c> non risolvibile produce comunque un documento segnaposto allo stesso indice (id = valore
/// di <c>usa</c>, campi vuoti), per evitare che l'assenza di quell'indice faccia scattare cascate V3/V4
/// dopo l'errore V19.
/// </para>
/// </summary>
internal static class RisolutoreCatalogo
{
    public static (IReadOnlyList<DocumentoDefinito> Documenti, IReadOnlyList<ErroreDefinizione> Errori) Risolvi(
        List<DocumentoRifYamlDto>? voci, Catalogo? catalogo, YamlMappingNode radice, string nomeFile)
    {
        var elenco = voci ?? [];
        var errori = new List<ErroreDefinizione>();
        var documenti = new List<DocumentoDefinito>();

        // Catalogo assente/non caricabile: un solo errore per l'intera definizione (non uno per voce
        // 'usa:'), altrimenti N errori di un catalogo rotto seppelliscono gli errori reali di ogni
        // prodotto che lo referenzia. V19 è soppressa per queste voci — non è colpa del prodotto.
        var catalogoMancante = catalogo is null && elenco.Any(v => !string.IsNullOrWhiteSpace(v.Usa));
        if (catalogoMancante)
        {
            var pos = NodoYaml.Posizione(radice, "documenti");
            errori.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                "Il catalogo condiviso non è caricabile: i riferimenti 'usa:' non possono essere risolti.", "catalogo"));
        }

        var catalogoPerId = catalogo?.Documenti.ToDictionary(d => d.Id) ?? new Dictionary<string, DocumentoDefinito>();

        for (var i = 0; i < elenco.Count; i++)
        {
            var voce = elenco[i];
            var usaValorizzato = !string.IsNullOrWhiteSpace(voce.Usa);
            var inlineValorizzato = !string.IsNullOrWhiteSpace(voce.Id) || voce.Campi is { Count: > 0 };

            if (usaValorizzato && inlineValorizzato)
            {
                errori.Add(ErroreVoce(radice, nomeFile, i, "usa",
                    $"La voce {i} di 'documenti' ha sia 'usa: {voce.Usa}' sia campi inline ('id'/'campi'): sono mutuamente esclusivi.", "V22"));
                documenti.Add(Segnaposto(voce.Usa ?? voce.Id ?? ""));
                continue;
            }

            if (usaValorizzato)
            {
                if (catalogoMancante)
                {
                    documenti.Add(Segnaposto(voce.Usa!));
                    continue;
                }

                if (!catalogoPerId.TryGetValue(voce.Usa!, out var base_))
                {
                    var idDisponibili = string.Join(", ", catalogoPerId.Keys.OrderBy(x => x, StringComparer.Ordinal));
                    errori.Add(ErroreVoce(radice, nomeFile, i, "usa",
                        $"'usa: {voce.Usa}' non risolve a nessun documento del catalogo. Id disponibili: {idDisponibili}.", "V19"));
                    documenti.Add(Segnaposto(voce.Usa!));
                    continue;
                }

                documenti.Add(RisolviUsa(base_, voce, i, radice, nomeFile, errori));
                continue;
            }

            documenti.Add(MappaInline(voce));
        }

        return (documenti, errori);
    }

    private static DocumentoDefinito RisolviUsa(
        DocumentoDefinito base_, DocumentoRifYamlDto voce, int indice, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var campi = base_.Campi;

        if (voce.SoloCampi is { Count: > 0 })
        {
            for (var k = 0; k < voce.SoloCampi.Count; k++)
            {
                var nome = voce.SoloCampi[k];
                if (campi.All(c => c.Nome != nome))
                    errori.Add(ErroreElemento(radice, nomeFile, indice, "solo_campi", k,
                        $"'solo_campi' referenzia il campo '{nome}', che non esiste nel documento di catalogo '{base_.Id}'.", "V21"));
            }

            campi = campi.Where(c => voce.SoloCampi.Contains(c.Nome)).ToList();
        }

        if (voce.CampiExtra is { Count: > 0 })
        {
            var estesi = new List<CampoDefinito>(campi);
            for (var k = 0; k < voce.CampiExtra.Count; k++)
            {
                var c = voce.CampiExtra[k];
                var nome = c.Nome ?? "";
                if (estesi.Any(x => x.Nome == nome))
                {
                    errori.Add(ErroreElementoCampo(radice, nomeFile, indice, "campi_extra", k,
                        $"'campi_extra' aggiunge il campo '{nome}', che collide con un campo già presente in '{base_.Id}'.", "V20"));
                    continue;
                }

                estesi.Add(new CampoDefinito(c.Id ?? "", nome, c.Tipo ?? "", c.Obbligatorio, c.Critico, c.Descrizione, c.Periodo, c.Gravita ?? GravitaValori.Attenzione));
            }

            campi = estesi;
        }

        var nome2 = voce.Sovrascrivi?.Nome ?? base_.Nome;
        var icona = voce.Sovrascrivi?.Icona ?? base_.Icona;
        return base_ with { Nome = nome2, Icona = icona, Campi = campi };
    }

    private static DocumentoDefinito MappaInline(DocumentoRifYamlDto d) => new(
        d.Id ?? "",
        d.Nome ?? "",
        d.Icona ?? "doc",
        new Riconoscimento(d.Riconoscimento?.AliasNomeFile ?? [], d.Riconoscimento?.IndiziContenuto),
        (d.Campi ?? []).Select(c => new CampoDefinito(c.Id ?? "", c.Nome ?? "", c.Tipo ?? "", c.Obbligatorio, c.Critico, c.Descrizione, c.Periodo, c.Gravita ?? GravitaValori.Attenzione)).ToList(),
        d.Famiglia);

    private static DocumentoDefinito Segnaposto(string id) => new(id, id, "doc", new Riconoscimento([], null), []);

    private static ErroreDefinizione ErroreVoce(YamlMappingNode radice, string nomeFile, int indiceDocumento, string chiave, string messaggio, string regola)
    {
        var pos = NodoYaml.Posizione(radice, "documenti", indiceDocumento, chiave);
        return new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, messaggio, regola);
    }

    private static ErroreDefinizione ErroreElemento(YamlMappingNode radice, string nomeFile, int indiceDocumento, string chiave, int indiceElemento, string messaggio, string regola)
    {
        var pos = NodoYaml.Posizione(radice, "documenti", indiceDocumento, chiave, indiceElemento);
        return new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, messaggio, regola);
    }

    private static ErroreDefinizione ErroreElementoCampo(YamlMappingNode radice, string nomeFile, int indiceDocumento, string chiave, int indiceElemento, string messaggio, string regola)
    {
        var pos = NodoYaml.Posizione(radice, "documenti", indiceDocumento, chiave, indiceElemento, "nome");
        return new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna, messaggio, regola);
    }
}
