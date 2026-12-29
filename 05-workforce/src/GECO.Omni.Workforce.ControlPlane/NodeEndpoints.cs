using System.Text.Json;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>Ciò che gli endpoint dei nodi usano.</summary>
/// <param name="Scheduler">Lo Scheduler.</param>
/// <param name="Nodes">Registro dei nodi.</param>
/// <param name="Keys">Chiavi dei nodi.</param>
/// <param name="Time">Orologio.</param>
/// <param name="Broker">Comandi verso i nodi remoti.</param>
public sealed record NodeApi(GECO.Omni.Workforce.Scheduling.TaskScheduler Scheduler, NodeRegistry Nodes, NodeKeyStore Keys, TimeProvider Time, NodeCommandBroker Broker);

/// <summary>
/// Gli endpoint che il Node Agent chiama (ADR-012). Ogni chiamata passa tre controlli, in quest'ordine: arriva da loopback, la chiave è quella <b>di quel nodo</b>,
/// e (per le chiamate su un task) il task è assegnato a quel nodo. Qualunque altra cosa è 401/403/409, senza dettagli.
/// </summary>
public static class NodeEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Registra gli endpoint.</summary>
    public static void Map(WebApplication app, NodeApi api)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(api);

        app.MapPost("/nodes/{id}/register", async (string id, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var body = await ReadAsync<NodeRegisterRequest>(ctx).ConfigureAwait(false);
            if (body is null) return Results.BadRequest();
            return api.Nodes.Register(id, body.Capabilities, api.Time.GetUtcNow())
                ? Results.Json(new NodeRegisterResponse(NodeProtocol.HeartbeatSeconds), Json)
                : Results.StatusCode(StatusCodes.Status403Forbidden); // nodo non previsto dai manifest o sospeso
        });

        app.MapPost("/nodes/{id}/heartbeat", async (string id, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var body = await ReadAsync<NodeHeartbeatRequest>(ctx).ConfigureAwait(false);
            if (body is null) return Results.BadRequest();
            if (!api.Scheduler.Heartbeat(id, body.RunningTaskIds))
                return Results.StatusCode(StatusCodes.Status409Conflict); // non registrato o dato per caduto: deve ri-registrarsi
            var stale = await api.Scheduler.StaleOnNodeAsync(id, body.RunningTaskIds, ctx.RequestAborted).ConfigureAwait(false);
            return Results.Json(new NodeHeartbeatResponse(api.Nodes.Find(id)?.Status == NodeStatus.Draining, stale), Json);
        });

        app.MapPost("/nodes/{id}/poll", async (string id, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var body = await ReadAsync<NodePollRequest>(ctx).ConfigureAwait(false);
            if (body is null) return Results.BadRequest();
            var deadline = api.Time.GetUtcNow() + TimeSpan.FromSeconds(Math.Clamp(body.WaitSeconds, 0, NodeProtocol.MaxPollWaitSeconds));
            while (true)
            {
                if (api.Nodes.Find(id) is not { IsReachable: true })
                    return Results.StatusCode(StatusCodes.Status409Conflict);
                var assigned = body.WantTasks ? await api.Scheduler.AssignedToAsync(id, ctx.RequestAborted).ConfigureAwait(false) : [];
                var commands = api.Broker.Drain(id);
                if (assigned.Count > 0 || commands.Count > 0 || api.Time.GetUtcNow() >= deadline)
                    return Results.Json(new NodePollResponse([.. assigned.Select(t => new NodeTaskAssignment(t.Id, t.Tenant, t.AgentId, t.Checkpoint))], commands), NodeJson.Options);
                try { await Task.Delay(250, ctx.RequestAborted).ConfigureAwait(false); }
                catch (OperationCanceledException) { return Results.StatusCode(StatusCodes.Status499ClientClosedRequest); }
            }
        });

        app.MapPost("/nodes/{id}/commands/{commandId}/result", async (string id, string commandId, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var body = await ReadAsync<NodeCommandResult>(ctx, NodeJson.Options, 2 * 1024 * 1024).ConfigureAwait(false);
            if (body is null) return Results.BadRequest();
            return api.Broker.Complete(id, commandId, body) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status409Conflict);
        });

        app.MapPost("/nodes/{id}/runs/{runId}/events", async (string id, string runId, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var body = await ReadAsync<RunEventBatch>(ctx, NodeJson.Options, 8 * 1024 * 1024).ConfigureAwait(false);
            if (body is null) return Results.BadRequest();
            return api.Broker.PostEvents(id, runId, body.Events) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status409Conflict);
        });

        app.MapPost("/nodes/{id}/tasks/{taskId}/{action}", async (string id, string taskId, string action, HttpContext ctx) =>
        {
            if (Reject(ctx, api, id) is { } denied) return denied;
            var task = await api.Scheduler.GetTaskAsync(taskId, ctx.RequestAborted).ConfigureAwait(false);
            if (task is null || task.NodeId != id || task.IsTerminal)
                return Results.StatusCode(StatusCodes.Status409Conflict); // non è (più) un task di questo nodo
            switch (action)
            {
                case "started":
                    await api.Scheduler.StartedAsync(taskId, ctx.RequestAborted).ConfigureAwait(false);
                    return Results.NoContent();
                case "checkpoint":
                    var cp = await ReadAsync<NodeCheckpointRequest>(ctx).ConfigureAwait(false);
                    if (cp is null || string.IsNullOrEmpty(cp.Checkpoint) || cp.Checkpoint.Length > 64 * 1024) return Results.BadRequest();
                    await api.Scheduler.CheckpointAsync(taskId, cp.Checkpoint, ctx.RequestAborted).ConfigureAwait(false);
                    return Results.NoContent();
                case "finished":
                    var fin = await ReadAsync<NodeFinishedRequest>(ctx).ConfigureAwait(false);
                    if (fin is null) return Results.BadRequest();
                    await api.Scheduler.FinishedAsync(taskId, fin.Success, fin.Note is { Length: > 500 } n ? n[..500] : fin.Note, ctx.RequestAborted).ConfigureAwait(false);
                    return Results.NoContent();
                default:
                    return Results.NotFound();
            }
        });
    }

    // Loopback + chiave del nodo. Stessa risposta per «nodo inesistente» e «chiave sbagliata»: non si fa scoprire quali nodi esistono.
    private static IResult? Reject(HttpContext ctx, NodeApi api, string nodeId)
    {
        // Da questa macchina o dalla rete Tailscale (cifrata, ADR-015); da qualunque altro posto no. Poi serve comunque la chiave di QUEL nodo.
        if (ctx.Connection.RemoteIpAddress is not { } ip || !GECO.Omni.Workforce.Domain.TailnetAddress.IsLocalOrTailnet(ip))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        var auth = ctx.Request.Headers.Authorization.ToString();
        var key = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth["Bearer ".Length..] : null;
        return api.Keys.Authenticate(nodeId, key) ? null : Results.StatusCode(StatusCodes.Status401Unauthorized);
    }

    private static ValueTask<T?> ReadAsync<T>(HttpContext ctx) where T : class => ReadAsync<T>(ctx, Json, 128 * 1024);

    private static async ValueTask<T?> ReadAsync<T>(HttpContext ctx, JsonSerializerOptions options, int maxBytes) where T : class
    {
        try
        {
            if (ctx.Request.ContentLength is { } length && length > maxBytes)
                return null;
            return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, options, ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
