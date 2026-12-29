using GECO.Omni.Istruttoria;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Etichette per la UI della demo (spec U8) — equivalente generico di <c>TipoDocumentoUi</c>
/// (App.CqsDemoWeb). A differenza del cablato, qui non serve una mappatura statica: nome e icona
/// vengono **dalla definizione attiva** (<c>DocumentoDefinito.Nome</c>/<c>Icona</c>), non da un enum
/// C#. Nessuna "categoria" separata: la definizione non la modella (spec §3.2) — il sottotitolo della
/// card documento riusa l'id tecnico del documento, comunque leggibile in una demo.
/// </summary>
internal static class DocumentoDefinitoUi
{
    /// <summary>Chiavi ammesse dallo sprite di <c>index.html</c> (spec §4.6). Una chiave sconosciuta nella definizione degrada a <c>doc</c>, mai un errore.</summary>
    private static readonly HashSet<string> IconeAmmesse = new(StringComparer.OrdinalIgnoreCase)
    {
        "doc", "id", "receipt", "camera", "shield", "user", "bolt", "check", "alert", "warn", "tri", "help", "play", "refresh", "mark",
    };

    public static string IconaValida(this DocumentoDefinito documento, bool comeFoto) =>
        comeFoto ? "camera" : (IconeAmmesse.Contains(documento.Icona) ? documento.Icona : "doc");
}
