using System.Net;
using System.Text.RegularExpressions;

namespace GECO.Corso.IntegrationTests.Infrastructure;

public static partial class HttpHelpers
{
    [GeneratedRegex("<input[^>]*type=\"hidden\"[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenInput();
    [GeneratedRegex("name=\"([^\"]+)\"")] private static partial Regex NameAttr();
    [GeneratedRegex("value=\"([^\"]*)\"")] private static partial Regex ValueAttr();

    /// <summary>Tutti i campi nascosti di una pagina (antiforgery, _handler, ...).</summary>
    public static Dictionary<string, string> HiddenFields(string html)
    {
        var d = new Dictionary<string, string>();
        foreach (Match m in HiddenInput().Matches(html))
        {
            var n = NameAttr().Match(m.Value);
            var v = ValueAttr().Match(m.Value);
            if (n.Success) d[n.Groups[1].Value] = v.Success ? WebUtility.HtmlDecode(v.Groups[1].Value) : "";
        }
        return d;
    }

    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient c, string url, IDictionary<string, string> campi, string? getUrl = null)
    {
        var get = await c.GetAsync(getUrl ?? url);
        var html = await get.Content.ReadAsStringAsync();
        var form = HiddenFields(html);
        foreach (var (k, v) in campi) form[k] = v;
        return await c.PostAsync(url, new FormUrlEncodedContent(form));
    }

    public static Task<HttpResponseMessage> LoginAsync(HttpClient c, string email, string password)
        => PostFormAsync(c, "/accedi", new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password });

    public static async Task<HttpClient> ClientLoggatoAsync(CorsoWebApplicationFactory f, string email)
    {
        var c = f.NewClient();
        var r = await LoginAsync(c, email, CorsoWebApplicationFactory.Password);
        if (r.StatusCode != HttpStatusCode.Redirect)
            throw new InvalidOperationException($"Login di {email} fallito: {(int)r.StatusCode}");
        return c;
    }

    /// <summary>Token antiforgery per le chiamate fetch: lo legge dal form di logout presente in ogni pagina studente.</summary>
    public static async Task<string> CsrfAsync(HttpClient c)
    {
        var html = await (await c.GetAsync("/profilo")).Content.ReadAsStringAsync();
        return HiddenFields(html).GetValueOrDefault("__RequestVerificationToken")
            ?? throw new InvalidOperationException("Token antiforgery non trovato");
    }

    public static HttpRequestMessage Json(HttpMethod m, string url, object? body, string csrf)
    {
        var r = new HttpRequestMessage(m, url);
        r.Headers.Add("X-CSRF-TOKEN", csrf);
        if (body is not null) r.Content = JsonContent.Create(body);
        return r;
    }
}
