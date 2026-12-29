using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Infrastructure.Sourcing;

/// <summary>Costanti configurabili (oggi fisse nel codice, non in un playbook: il testo non chiede altro) per il costo stimato di un dossier per profondità.</summary>
public static class SourcingCostPolicy
{
    public const double LeggeroCostUnits = 1;
    public const double MedioCostUnits = 5;
    public const double CompletoCostUnits = 20;

    public static double CostFor(DossierDepth depth) => depth switch
    {
        DossierDepth.Leggero => LeggeroCostUnits,
        DossierDepth.Medio => MedioCostUnits,
        DossierDepth.Completo => CompletoCostUnits,
        _ => 0
    };
}
