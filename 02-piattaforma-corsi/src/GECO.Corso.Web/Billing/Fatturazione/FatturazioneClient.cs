using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Billing.Fatturazione;

public record FtRiga(string Descrizione, decimal Quantita, decimal PrezzoUnitario);

public record FtCreaFattura
{
    public int? ClienteId { get; init; }
    public string? RagioneSociale { get; init; }
    public string? PartitaIVA { get; init; }
    public DateOnly DataFattura { get; init; }
    public Guid ContoCorrenteId { get; init; }
    public bool IvaEsente { get; init; }
    public string? Causale { get; init; }
    public decimal? TotaleAtteso { get; init; }
    public List<FtRiga> Righe { get; init; } = [];
}

public record FtClienteNuovo(string? RagioneSociale, string? PartitaIVA, string? Indirizzo, string? Citta, string? CAP, string? Nazione);
public record FtClienteEsito(int Id, bool Creato);
public record FtEsito(Guid Id, string NumeroFattura);

public class FatturazioneException(string messaggio, int? stato = null, bool definitivo = false) : Exception(messaggio)
{
    public int? Stato { get; } = stato;
    /// <summary>Errore che un nuovo tentativo non risolve (richiesta rifiutata come non valida).</summary>
    public bool Definitivo { get; } = definitivo;
}

/// <summary>Cosa il portale chiede a GECO.Fatturazione. Dietro un'interfaccia perché nei test non c'è rete.</summary>
public interface IFatturazioneClient
{
    Task<FtClienteEsito> CreaClienteAsync(FtClienteNuovo cliente, CancellationToken ct = default);
    /// <summary><paramref name="chiave"/> va in Idempotency-Key: lo stesso valore a ogni tentativo, così una fattura non nasce due volte.</summary>
    Task<FtEsito> CreaFatturaAsync(FtCreaFattura corpo, string chiave, CancellationToken ct = default);
}

public sealed class FatturazioneClient(HttpClient http, IOptions<FatturazioneOptions> opts, TimeProvider time) : IFatturazioneClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly FatturazioneOptions _o = opts.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _scade;

    public async Task<FtClienteEsito> CreaClienteAsync(FtClienteNuovo cliente, CancellationToken ct = default)
    {
        using var r = await InviaAsync("/api/clienti", cliente, null, ct);
        return (await r.Content.ReadFromJsonAsync<FtClienteEsito>(Json, ct)) ?? throw new FatturazioneException("Risposta vuota da Fatturazione.");
    }

    public async Task<FtEsito> CreaFatturaAsync(FtCreaFattura corpo, string chiave, CancellationToken ct = default)
    {
        using var r = await InviaAsync("/api/fatture", corpo, chiave, ct);
        return (await r.Content.ReadFromJsonAsync<FtEsito>(Json, ct)) ?? throw new FatturazioneException("Risposta vuota da Fatturazione.");
    }

    private async Task<HttpResponseMessage> InviaAsync<T>(string percorso, T corpo, string? chiave, CancellationToken ct)
    {
        var token = await TokenAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, _o.BaseUrl.TrimEnd('/') + percorso) { Content = JsonContent.Create(corpo, options: Json) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (chiave is not null) req.Headers.Add("Idempotency-Key", chiave);
        HttpResponseMessage resp;
        try { resp = await http.SendAsync(req, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        { throw new FatturazioneException("Fatturazione non raggiungibile: " + e.Message); }

        if (resp.IsSuccessStatusCode) return resp;
        var testo = await resp.Content.ReadAsStringAsync(ct);
        var stato = (int)resp.StatusCode;
        if (stato == 401) _token = null;                       // token scaduto o revocato: al prossimo giro se ne chiede uno nuovo
        resp.Dispose();
        // 4xx (tranne 401/408/429) = la richiesta è sbagliata: riprovare uguale non serve
        var definitivo = stato is >= 400 and < 500 && stato is not (401 or 408 or 429);
        throw new FatturazioneException($"Fatturazione ha risposto {stato}: {Breve(testo)}", stato, definitivo);
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && time.GetUtcNow() < _scade) return _token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && time.GetUtcNow() < _scade) return _token;
            using var req = new HttpRequestMessage(HttpMethod.Post, _o.Authority.TrimEnd('/') + "/connect/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials", ["client_id"] = _o.ClientId,
                    ["client_secret"] = _o.ClientSecret, ["scope"] = _o.Scope,
                }),
            };
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) throw new FatturazioneException($"GECO.Auth ha rifiutato il token ({(int)resp.StatusCode}).", (int)resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            _token = doc.RootElement.GetProperty("access_token").GetString() ?? throw new FatturazioneException("Token vuoto.");
            var scadeTra = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var sec) ? sec : 300;
            _scade = time.GetUtcNow().AddSeconds(Math.Max(30, scadeTra - 60));
            return _token;
        }
        finally { _lock.Release(); }
    }

    private static string Breve(string s) => s.Length > 300 ? s[..300] : s;
}
