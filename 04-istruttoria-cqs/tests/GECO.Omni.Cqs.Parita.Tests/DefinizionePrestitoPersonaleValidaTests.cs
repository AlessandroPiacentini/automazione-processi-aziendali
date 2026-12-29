using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// <c>data/definizioni/prestito-personale.yaml</c> (Fase 8, spec: seconda definizione — la prova che
/// il motore generico gira su un dominio diverso da CQS senza toccare una riga di C#) deve essere
/// valida secondo le regole V1–V18, allo stesso modo di <see cref="DefinizioneCqsValidaTests"/>.
/// </summary>
public class DefinizionePrestitoPersonaleValidaTests
{
    [Fact]
    public void Prestito_personale_yaml_e_valida()
    {
        var esito = DefinizioniDiRepo.Carica("prestito-personale");

        Assert.True(esito.Validazione.Valida,
            string.Join("\n", esito.Validazione.Errori.Select(e => $"{e.Regola} (riga {e.Riga}, colonna {e.Colonna}): {e.Messaggio}")));
    }

    [Fact]
    public void Prestito_personale_ha_due_varianti_e_nessun_nodo_pipeline_per_capacita_inattive()
    {
        var esito = DefinizioniDiRepo.Carica("prestito-personale");
        var definizione = esito.Definizione!;

        Assert.Equal(2, definizione.Varianti.Count);
        Assert.False(definizione.Aml.Attivo);
        Assert.False(definizione.Giudice.Attivo);
        Assert.DoesNotContain(definizione.Pipeline, p => p.Capacita is CapacitaValori.Aml or CapacitaValori.Giudice);
    }
}
