using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// <c>data/definizioni/cqs.yaml</c> deve essere valida secondo le regole V1–V18 (Fase 1) — condizione
/// necessaria perché il test di parità (spec §6) abbia senso.
/// </summary>
public class DefinizioneCqsValidaTests
{
    [Fact]
    public void Cqs_yaml_e_valida()
    {
        var esito = DefinizioniDiRepo.Carica("cqs");

        Assert.True(esito.Validazione.Valida,
            string.Join("\n", esito.Validazione.Errori.Select(e => $"{e.Regola} (riga {e.Riga}, colonna {e.Colonna}): {e.Messaggio}")));
    }
}
