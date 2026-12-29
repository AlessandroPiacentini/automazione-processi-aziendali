using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace GECO.Omni.Workforce.NodeAgent;

/// <summary>Esito di una chiamata al control plane.</summary>
public enum CallResult
{
    /// <summary>Accettata.</summary>
    Ok,

    /// <summary>Il control plane non considera più valido lo stato del nodo o del task (409): il nodo deve ri-registrarsi o lasciar perdere il task.</summary>
    Conflict,

    /// <summary>Nodo non ammesso (403): non previsto dai manifest o sospeso.</summary>
    Forbidden,
}

/// <summary>La chiave del nodo è rifiutata (401): inutile riprovare, serve una chiave nuova (<c>NodeKeyStore.Enroll</c>).</summary>
public sealed class NodeAuthenticationException(string message) : Exception(message);

/// <summary>Il client HTTP del protocollo (ADR-012). Non scrive mai la chiave in un messaggio d'errore.</summary>
public sealed class NodeAgentClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly string _nodeId;

    /// <summary>Crea il client. <paramref name="http"/> ha già <c>BaseAddress</c> e un timeout più lungo della poll.</summary>
    public NodeAgentClient(HttpClient http, string nodeId, string key)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _http = http;
        _nodeId = nodeId;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    /// <summary>Si presenta.</summary>
    public async Task<(CallResult Result, NodeRegisterResponse? Response)> RegisterAsync(IReadOnlyList<string> capabilities, CancellationToken ct) =>
        await SendAsync<NodeRegisterRequest, NodeRegisterResponse>($"nodes/{_nodeId}/register", new NodeRegisterRequest(capabilities), ct).ConfigureAwait(false);

    /// <summary>Heartbeat.</summary>
    public async Task<(CallResult Result, NodeHeartbeatResponse? Response)> HeartbeatAsync(IReadOnlyList<string> running, CancellationToken ct) =>
        await SendAsync<NodeHeartbeatRequest, NodeHeartbeatResponse>($"nodes/{_nodeId}/heartbeat", new NodeHeartbeatRequest(running), ct).ConfigureAwait(false);

    /// <summary>Chiede lavoro (long-poll).</summary>
    public async Task<(CallResult Result, NodePollResponse? Response)> PollAsync(int waitSeconds, bool wantTasks, CancellationToken ct) =>
        await SendAsync<NodePollRequest, NodePollResponse>($"nodes/{_nodeId}/poll", new NodePollRequest(waitSeconds, wantTasks), ct).ConfigureAwait(false);

    /// <summary>La risposta a un comando.</summary>
    public async Task<CallResult> PostCommandResultAsync(string commandId, NodeCommandResult result, CancellationToken ct) =>
        (await SendAsync<NodeCommandResult, object>($"nodes/{_nodeId}/commands/{Uri.EscapeDataString(commandId)}/result", result, ct).ConfigureAwait(false)).Item1;

    /// <summary>Eventi di un turno.</summary>
    public async Task<CallResult> PostEventsAsync(string runId, IReadOnlyList<AgentRunEvent> events, CancellationToken ct) =>
        (await SendAsync<RunEventBatch, object>($"nodes/{_nodeId}/runs/{Uri.EscapeDataString(runId)}/events", new RunEventBatch(events), ct).ConfigureAwait(false)).Item1;

    /// <summary>Il task è partito.</summary>
    public async Task<CallResult> StartedAsync(string taskId, CancellationToken ct) =>
        (await SendAsync<object, object>($"nodes/{_nodeId}/tasks/{Uri.EscapeDataString(taskId)}/started", new { }, ct).ConfigureAwait(false)).Item1;

    /// <summary>Un checkpoint.</summary>
    public async Task<CallResult> CheckpointAsync(string taskId, string checkpoint, CancellationToken ct) =>
        (await SendAsync<NodeCheckpointRequest, object>($"nodes/{_nodeId}/tasks/{Uri.EscapeDataString(taskId)}/checkpoint", new NodeCheckpointRequest(checkpoint), ct).ConfigureAwait(false)).Item1;

    /// <summary>Il task è finito.</summary>
    public async Task<CallResult> FinishedAsync(string taskId, bool success, string? note, CancellationToken ct) =>
        (await SendAsync<NodeFinishedRequest, object>($"nodes/{_nodeId}/tasks/{Uri.EscapeDataString(taskId)}/finished", new NodeFinishedRequest(success, note), ct).ConfigureAwait(false)).Item1;

    private async Task<(CallResult Result, TResponse? Response)> SendAsync<TRequest, TResponse>(string path, TRequest body, CancellationToken ct) where TResponse : class
    {
        using var response = await _http.PostAsJsonAsync(path, body, NodeJson.Options, ct).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new NodeAuthenticationException($"Il control plane ha rifiutato la chiave del nodo {_nodeId}.");
            case HttpStatusCode.Forbidden:
                return (CallResult.Forbidden, null);
            case HttpStatusCode.Conflict:
                return (CallResult.Conflict, null);
        }
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.NoContent || typeof(TResponse) == typeof(object))
            return (CallResult.Ok, null);
        return (CallResult.Ok, await response.Content.ReadFromJsonAsync<TResponse>(NodeJson.Options, ct).ConfigureAwait(false));
    }
}
