namespace GECO.CRM.Web.Components.Ui;

public enum ToastVariant
{
    Success,
    Error,
    Info
}

public sealed record ToastMessage(Guid Id, string Text, ToastVariant Variant);

/// <summary>
/// Scoped per circuito Blazor Server: <see cref="ToastHost"/> (isola in MainLayout) e le pagine che
/// chiamano <see cref="Show"/> condividono la stessa istanza perché vivono nello stesso circuito,
/// anche se sono "isole" InteractiveServer separate — vedi nota in AppSidebar.razor sul motivo per
/// cui il collasso sidebar invece NON può usare un servizio scoped (lì serve stato lato client puro).
/// </summary>
public sealed class ToastService
{
    public event Action<ToastMessage>? OnToast;

    public void Show(string text, ToastVariant variant = ToastVariant.Success) =>
        OnToast?.Invoke(new ToastMessage(Guid.NewGuid(), text, variant));

    public void Success(string text) => Show(text, ToastVariant.Success);
    public void Error(string text) => Show(text, ToastVariant.Error);
    public void Info(string text) => Show(text, ToastVariant.Info);
}
