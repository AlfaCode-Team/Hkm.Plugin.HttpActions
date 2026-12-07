using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AlfacodeTeam.ServicePlatform.Container;
using AlfacodeTeam.ServicePlatform.Contracts;
using AlfacodeTeam.ServicePlatform.Pipelines.Actions;
using Hkm.Plugin.Http.Api.Contracts;
using Hkm.Plugin.HttpRouting.Api.Contracts;
using Hkm.Plugin.Json;
using Hkm.Plugin.Json.Api.Contracts;

namespace Hkm.Plugin.HttpActions;

/// <summary>
/// <c>http.actions</c> — turning an HTTP request into a kernel action dispatch.
/// </summary>
/// <remarks>
/// <para>
/// THIS IS THE ONE PLUGIN THAT KNOWS BOTH WORLDS, and keeping it to one plugin is
/// the point. The HTTP plugins know nothing about the kernel's actions; the kernel
/// knows nothing about HTTP. An application that wants a server without the kernel's
/// module system leaves this out; one that wants actions driven by a CLI instead of a
/// socket leaves out the HTTP plugins.
/// </para>
/// <para>
/// THE KERNEL'S GATEWAY REMAINS THE AUTHORITY ON IDENTITY. This bridge passes
/// <see cref="IHttpContext.Identity"/> into the dispatch, and that identity is an
/// ASSERTION by whatever HTTP middleware set it — the gateway does not counter-sign
/// it. If an application installs any security layer, the layers decide, and an
/// identity they decline to vouch for is replaced by a guest before any service sees
/// it. See <c>SecurityGateway.IsAuthoritative</c>.
/// </para>
/// </remarks>
public sealed class Module : ModuleBase
{
    /// <inheritdoc />
    public override string Solves => "http.actions";

    /// <inheritdoc />
    public override IReadOnlyList<string> Requires => ["http.protocol", "http.routing", "json.codec"];

    /// <inheritdoc />
    public override void Register(ModuleContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);
    }
}

/// <summary>
/// Dispatches to a kernel action and renders the result as HTTP.
/// </summary>
/// <remarks>
/// <para>
/// THE PAYLOAD IS DESERIALISED FROM THE BODY ONLY WHEN THE ACTION WANTS ONE. The
/// kernel classified every handler's parameters at boot, so the bridge is told the
/// payload type rather than guessing — which means a GET with no body does not
/// attempt a JSON parse, and a POST to an action that takes no payload does not
/// silently ignore one.
/// </para>
/// </remarks>
public sealed class ActionDispatchMiddleware : IHttpMiddleware
{
    private readonly IActionDispatcher _actions;
    private readonly IJsonCodec _json;
    private readonly ActionRouteMap _map;
    private readonly long _maxJsonBytes;

    public ActionDispatchMiddleware(
        IActionDispatcher actions,
        IJsonCodec json,
        ActionRouteMap map,
        long maxJsonBytes = 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(map);

        _actions = actions;
        _json = json;
        _map = map;
        _maxJsonBytes = maxJsonBytes;
    }

    /// <inheritdoc />
    /// <remarks>40: the feature band, after routing and static files have had theirs.</remarks>
    public int Order => 40;

    /// <inheritdoc />
    public async Task InvokeAsync(IHttpContext context, HttpDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var route = context.Route();

        if (route is null || !_map.TryGetAction(route, out var action, out var payloadType))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        object? payload = null;

        if (payloadType is not null)
        {
            payload = await ReadPayloadAsync(context, payloadType).ConfigureAwait(false);

            if (payload is null && context.Response.HasStarted)
            {
                // ReadPayloadAsync already answered — a malformed body, or the wrong
                // content type. Nothing further to do.
                return;
            }
        }

        var result = await _actions
            .DispatchAsync(action, payload, context.Identity, context.RequestAborted)
            .ConfigureAwait(false);

        await RenderAsync(context, result).ConfigureAwait(false);
    }

    private async Task<object?> ReadPayloadAsync(IHttpContext context, Type payloadType)
    {
        var request = context.Request;

        // ROUTE PARAMETERS COUNT AS PAYLOAD DATA. For `GET /users/{id}` there is no
        // body, and the action still needs the id — so the captured parameters are
        // bound into the payload type. Without this, every read action would need a
        // body, which is not what a GET is.
        if (!request.HasBody)
        {
            return ActionPayloadBinder.FromRouteValues(context, payloadType, _json);
        }

        var contentType = request.ContentType ?? string.Empty;

        if (!contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            // 415, NOT A GUESS. Attempting to parse a form body as JSON produces a
            // confusing 400 about a brace; naming the expected type tells the client
            // what to change.
            context.Response.StatusCode = 415;
            context.Response.ContentType = "application/json; charset=utf-8";
            await WriteErrorAsync(context, "request.unsupported_media_type",
                "This endpoint accepts application/json.").ConfigureAwait(false);
            return null;
        }

        try
        {
            return await _json
                .ReadAsync(request.Body, payloadType, _maxJsonBytes, context.RequestAborted)
                .ConfigureAwait(false);
        }
        catch (JsonTooLargeException)
        {
            context.Response.StatusCode = 413;
            context.Response.ContentType = "application/json; charset=utf-8";
            await WriteErrorAsync(context, "request.body_too_large",
                "The request body is larger than this endpoint accepts.").ConfigureAwait(false);
            return null;
        }
        catch (System.Text.Json.JsonException)
        {
            // THE PARSER'S MESSAGE IS NOT ECHOED. It names byte offsets and property
            // paths from the document, which is the client's own data coming back —
            // harmless here, but the same habit on a server-side document leaks its
            // structure. One fixed sentence, and the detail is in the log.
            context.Response.StatusCode = 400;
            context.Response.ContentType = "application/json; charset=utf-8";
            await WriteErrorAsync(context, "request.malformed_json",
                "The request body is not valid JSON.").ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>
    /// Render an <see cref="ActionResult"/> as an HTTP response.
    /// </summary>
    /// <remarks>
    /// THE STATUS COMES FROM THE KERNEL'S OWN MAPPING. <c>ActionStatus</c> already
    /// carries an HTTP code — the kernel defined it that way so that a desktop host
    /// and a server host report the same outcome the same way — so this does not
    /// re-derive one from the exception type and cannot disagree with the rest of the
    /// application about what a validation failure is.
    /// </remarks>
    private async Task RenderAsync(IHttpContext context, ActionResult result)
    {
        // THE KERNEL'S OWN MAPPING, not a cast of the enum. ActionStatus.Invalid is
        // 13 and the HTTP status is 422; casting would send "HTTP/1.1 13", which is
        // not a status code at all. ToHttpStatus exists precisely so a desktop host
        // and a server host report the same outcome the same way.
        context.Response.StatusCode = result.Status.ToHttpStatus();
        context.Response.Headers.Set("X-Correlation-Id", context.CorrelationId);

        if (result.IsFailure)
        {
            context.Response.ContentType = "application/json; charset=utf-8";

            var error = result.Error!;
            var body = _json.SerializeToUtf8(new
            {
                error = new
                {
                    code = error.Code,
                    message = error.Message,
                    requestId = context.CorrelationId,
                    fields = error.Fields is { Count: > 0 } ? error.Fields : null,
                },
            });

            context.Response.ContentLength = body.Length;
            await context.Response.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
            await context.Response.CompleteAsync(context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (result.Value<object>() is null)
        {
            // A success with nothing to say. 204 carries no body, which the response
            // writer enforces.
            if (context.Response.StatusCode == 200)
            {
                context.Response.StatusCode = 204;
            }

            await context.Response.CompleteAsync(context.RequestAborted).ConfigureAwait(false);
            return;
        }

        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = _json.SerializeToUtf8(result.Value<object>());
        context.Response.ContentLength = payload.Length;
        await context.Response.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
        await context.Response.CompleteAsync(context.RequestAborted).ConfigureAwait(false);
    }

    private async Task WriteErrorAsync(IHttpContext context, string code, string message)
    {
        var body = _json.SerializeToUtf8(new
        {
            error = new
            {
                code,
                message,
                requestId = context.CorrelationId,
            },
        });

        context.Response.ContentLength = body.Length;
        await context.Response.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
        await context.Response.CompleteAsync(context.RequestAborted).ConfigureAwait(false);
    }
}

/// <summary>
/// What the bridge needs from a kernel: dispatch one action.
/// </summary>
/// <remarks>
/// AN INTERFACE RATHER THAN THE KERNEL'S <c>ActionPipeline</c>, so this plugin can
/// be tested with a fake and so a host can interpose — rate limiting per action, a
/// circuit breaker — without the bridge knowing.
/// </remarks>
public interface IActionDispatcher
{
    /// <summary>Dispatch an action and return its result.</summary>
    Task<ActionResult> DispatchAsync(
        string action,
        object? payload,
        AlfacodeTeam.ServicePlatform.Security.Identity identity,
        System.Threading.CancellationToken cancellationToken);
}
