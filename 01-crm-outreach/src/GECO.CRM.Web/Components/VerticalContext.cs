namespace GECO.CRM.Web.Components;

/// <summary>
/// Selettore globale di verticale. Scoped per circuito Blazor Server: <see cref="Layout.AppTopbar"/>
/// (dove vive il dropdown) e le pagine filtrabili (Contatti, Pipeline, ...) condividono la stessa
/// istanza pur essendo "isole" InteractiveServer separate — stesso meccanismo già usato da
/// <see cref="Ui.ToastService"/> (vedi il suo commento: DI Scoped propaga correttamente tra isole
/// nello stesso circuito, a differenza di parametri/EventCallback Blazor). Non serve quindi il
/// CustomEvent JS usato da sidebar.js per la propagazione in-app; JS/localStorage restano necessari
/// solo per la persistenza oltre il circuito corrente (nuova tab, refresh) — vedi
/// wwwroot/js/verticalContext.js, letto da AppTopbar al primo render.
/// </summary>
public sealed class VerticalContext
{
    public Guid? SelectedVerticalId { get; private set; }
    public string? SelectedVerticalKey { get; private set; }
    public string? SelectedVerticalName { get; private set; }

    public event Action? Changed;

    public void SetSelected(Guid? id, string? key, string? name)
    {
        if (SelectedVerticalId == id)
        {
            return;
        }
        SelectedVerticalId = id;
        SelectedVerticalKey = key;
        SelectedVerticalName = name;
        Changed?.Invoke();
    }
}
