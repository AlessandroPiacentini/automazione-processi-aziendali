using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GECO.Omni.Cqs.Server.Errori;

/// <summary>Una risposta registrata per una chiave di idempotenza — rigiocata se la stessa chiave arriva di nuovo entro <see cref="Scadenza"/>.</summary>
public sealed record VoceIdempotenza(string CorpoHash, int Status, string CorpoRisposta, DateTimeOffset Scadenza);

/// <summary>
/// Registro delle chiavi di idempotenza (docs/architettura/api-integrazione.md §2: "stessa chiave + stesso corpo entro
/// 24h → stessa risposta"). In memoria — sufficiente per il POC a singola istanza (dichiarato: un
/// riavvio del processo perde il registro, un client che ripete la stessa chiave subito dopo un riavvio
/// rieseguirebbe l'operazione invece di rigiocare la risposta — F4.x se il prodotto va multi-istanza).
/// </summary>
public sealed class IdempotencyStoreInMemoria
{
    private readonly ConcurrentDictionary<(string TenantId, string Chiave), VoceIdempotenza> _voci = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    public VoceIdempotenza? Cerca(string tenantId, string chiave)
    {
        if (!_voci.TryGetValue((tenantId, chiave), out var voce))
            return null;
        if (voce.Scadenza < DateTimeOffset.UtcNow)
        {
            _voci.TryRemove((tenantId, chiave), out _);
            return null;
        }
        return voce;
    }

    public void Registra(string tenantId, string chiave, string corpoHash, int status, string corpoRisposta) =>
        _voci[(tenantId, chiave)] = new VoceIdempotenza(corpoHash, status, corpoRisposta, DateTimeOffset.UtcNow.Add(Ttl));
}

/// <summary>Applica la disciplina di idempotenza a un'operazione POST — vedi §2, righe "Idempotenza".</summary>
public static class Idempotenza
{
    public const string NomeIntestazione = "Idempotency-Key";

    public static async Task<IResult> EseguiAsync<TCorpo>(HttpRequest request, IdempotencyStoreInMemoria store, string tenantId, TCorpo corpo, Func<Task<IResult>> operazione)
    {
        if (!request.Headers.TryGetValue(NomeIntestazione, out var valori) || string.IsNullOrWhiteSpace(valori.ToString()))
            return ProblemaHttp.Risultato(StatusCodes.Status400BadRequest, CodiceErrore.IdempotencyKeyMancante, $"L'intestazione '{NomeIntestazione}' è obbligatoria su questa operazione.");

        var chiave = valori.ToString();
        var corpoJson = JsonSerializer.Serialize(corpo);
        var corpoHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(corpoJson)));

        var precedente = store.Cerca(tenantId, chiave);
        if (precedente is not null)
        {
            if (precedente.CorpoHash != corpoHash)
            {
                return ProblemaHttp.Risultato(StatusCodes.Status409Conflict, CodiceErrore.IdempotencyKeyConflitto,
                    $"La chiave '{chiave}' è già stata usata con un corpo diverso.");
            }
            return Results.Content(precedente.CorpoRisposta, "application/json", statusCode: precedente.Status);
        }

        var risultato = await operazione();

        // Registra solo esiti di successo (2xx): un errore transitorio (5xx) non deve congelare una
        // chiave che il client rimanderà legittimamente dopo aver corretto o riprovato.
        if (risultato is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } conStato && risultato is IValueHttpResult valore)
        {
            var corpoRisposta = JsonSerializer.Serialize(valore.Value);
            store.Registra(tenantId, chiave, corpoHash, conStato.StatusCode ?? StatusCodes.Status200OK, corpoRisposta);
        }

        return risultato;
    }
}
