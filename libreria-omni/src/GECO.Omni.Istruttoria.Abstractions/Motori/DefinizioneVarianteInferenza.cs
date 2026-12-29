namespace GECO.Omni.Istruttoria;

/// <summary>Deduce la variante di un fascicolo dai documenti riconosciuti — sostituisce <c>PlateaInferenza</c> cablato.</summary>
public interface IDefinizioneVarianteInferenza
{
    /// <summary>Applica <c>deduzione_variante.regole</c> in ordine, restituendo la prima variante la cui regola trova un documento presente; altrimenti la variante predefinita.</summary>
    string Deduci(IEnumerable<string> documentiRiconosciuti);
}

/// <inheritdoc cref="IDefinizioneVarianteInferenza"/>
public sealed class DefinizioneVarianteInferenza(DefinizioneFascicolo definizione) : IDefinizioneVarianteInferenza
{
    /// <inheritdoc />
    public string Deduci(IEnumerable<string> documentiRiconosciuti)
    {
        if (definizione.DeduzioneVariante is null)
            return VariantePredefinita();

        var presenti = documentiRiconosciuti as ICollection<string> ?? documentiRiconosciuti.ToList();
        foreach (var regola in definizione.DeduzioneVariante.Regole)
        {
            if (presenti.Contains(regola.SePresente))
                return regola.Allora;
        }

        return definizione.DeduzioneVariante.Predefinita is { Length: > 0 } predefinita ? predefinita : VariantePredefinita();
    }

    private string VariantePredefinita() =>
        definizione.Varianti.FirstOrDefault(v => v.Predefinita)?.Id
        ?? definizione.Varianti.FirstOrDefault()?.Id
        ?? "";
}
