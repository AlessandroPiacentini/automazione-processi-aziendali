namespace GECO.Omni.Cqs;

/// <summary>Verifica la completezza documentale di una pratica rispetto alla checklist della sua platea (§6 del documento sorgente).</summary>
public interface ICompletenessChecker
{
    /// <summary>Confronta i documenti presenti nella pratica con la checklist obbligatoria della sua platea.</summary>
    CompletezzaResult Verifica(Pratica pratica);
}
