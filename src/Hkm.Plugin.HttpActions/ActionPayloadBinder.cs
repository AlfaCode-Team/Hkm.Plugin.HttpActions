using System;
using System.Collections.Generic;
using Hkm.Plugin.Http.Api.Contracts;
using Hkm.Plugin.HttpRouting.Api.Contracts;
using Hkm.Plugin.Json.Api.Contracts;

namespace Hkm.Plugin.HttpActions;

/// <summary>
/// Builds an action payload from route parameters and the query string, for a
/// request with no body.
/// </summary>
/// <remarks>
/// <para>
/// WHY THIS EXISTS AT ALL. <c>GET /users/{id}</c> has no body and the action still
/// needs the id. Without this every read action would have to accept a POST, which
/// is not what GET means and breaks caching, link sharing and HEAD.
/// </para>
/// <para>
/// IT GOES THROUGH JSON RATHER THAN REFLECTION, deliberately. Route values and query
/// values are strings; the payload type's properties are <c>int</c>, <c>Guid</c>,
/// <c>DateTimeOffset</c>, an enum. Writing the conversions by hand means
/// reimplementing a type converter — and then having the server's idea of how a date
/// parses differ from the one the JSON body path uses, so the same field behaves
/// differently on GET and POST. Building a small JSON object and handing it to the
/// configured codec means ONE conversion policy for the whole application.
/// </para>
/// <para>
/// ROUTE VALUES WIN OVER QUERY VALUES. The path is the resource's identity and the
/// query is a modifier, so <c>/users/7?id=9</c> is user 7 — anything else would let a
/// query parameter override the authorisation subject the route named.
/// </para>
/// </remarks>
internal static class ActionPayloadBinder
{
    /// <summary>Bind a payload from the route and query, or <c>null</c> when there is nothing to bind.</summary>
    public static object? FromRouteValues(IHttpContext context, Type payloadType, IJsonCodec json)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(payloadType);
        ArgumentNullException.ThrowIfNull(json);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var pair in context.Request.Query)
        {
            values[pair.Key] = pair.Value;
        }

        if (context.Items.TryGetValue(RoutingKeys.Parameters, out var captured)
            && captured is IReadOnlyDictionary<string, string> parameters)
        {
            foreach (var pair in parameters)
            {
                // Route values LAST, so they overwrite a query value of the same name.
                // See the type's remarks.
                values[pair.Key] = pair.Value;
            }
        }

        if (values.Count == 0)
        {
            // NOTHING TO BIND. Returning null rather than an empty instance lets the
            // kernel apply its own rule: a reference-typed parameter accepts null, and
            // a required value-typed one fails with a message naming the action. That
            // is a better error than a payload object with every field at its default.
            return null;
        }

        var document = json.SerializeToUtf8(values);
        return json.Deserialize(document, payloadType);
    }
}
