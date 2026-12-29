namespace GECO.Omni.Workforce;

/// <summary>Dice se un reparto può ricevere lavoro: un reparto appena creato non ne accetta finché il CEO non ne avvia l'onboarding (doc 12 §4).</summary>
public interface ITenantWorkGate
{
    /// <summary>Il motivo per cui il reparto non accetta lavoro, o null se lo accetta.</summary>
    /// <param name="tenant">Il tenant.</param>
    string? RejectWork(string tenant);
}
