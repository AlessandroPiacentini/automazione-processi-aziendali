namespace GECO.CRM.Domain.Enums;

/// <summary>La forma dedotta della parte locale di un indirizzo email da nome e cognome.</summary>
public enum EmailPatternType
{
    NomeCognome,
    NCognome,
    Nome,
    CognomeNome,
    NomePuntoCognome,
    Iniziali,
    Sconosciuto
}
