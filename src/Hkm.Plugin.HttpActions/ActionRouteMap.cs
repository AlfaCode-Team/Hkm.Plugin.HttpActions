using System;
using System.Collections.Generic;
using Hkm.Plugin.HttpRouting.Api.Contracts;

namespace Hkm.Plugin.HttpActions;

/// <summary>
/// Which kernel action a route dispatches to, and what payload type it takes.
/// </summary>
/// <remarks>
/// <para>
/// BUILT AT STARTUP FROM THE KERNEL'S COMPILED MANIFEST, so the payload type is read
/// from the handler the kernel already validated rather than guessed from the request.
/// The kernel's boot refuses an action whose handler has a parameter it cannot bind
/// or two that both look like a payload — which means by the time this map is built,
/// "what does this action take?" has exactly one answer.
/// </para>
/// <para>
/// IT IS KEYED ON THE ROUTE OBJECT, not on the pattern string. Two hosts can serve
/// the same path with different actions, and a pattern key would collapse them.
/// </para>
/// </remarks>
public sealed class ActionRouteMap
{
    private readonly Dictionary<RouteEntry, Entry> _byRoute = new(ReferenceComparer.Instance);
    private readonly Dictionary<string, Entry> _byName = new(StringComparer.Ordinal);

    /// <summary>Map a route to an action.</summary>
    /// <param name="payloadType">
    /// The action's payload type, or <c>null</c> when it takes none. Read from the
    /// kernel's compiled action, never inferred here.
    /// </param>
    public ActionRouteMap Map(RouteEntry route, string action, Type? payloadType = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(action);

        var entry = new Entry(action, payloadType);
        _byRoute[route] = entry;
        _byName[action] = entry;
        return this;
    }

    /// <summary>What does this route dispatch to?</summary>
    public bool TryGetAction(RouteEntry route, out string action, out Type? payloadType)
    {
        ArgumentNullException.ThrowIfNull(route);

        if (_byRoute.TryGetValue(route, out var entry))
        {
            action = entry.Action;
            payloadType = entry.PayloadType;
            return true;
        }

        action = string.Empty;
        payloadType = null;
        return false;
    }

    /// <summary>How many routes dispatch to an action.</summary>
    public int Count => _byRoute.Count;

    private readonly record struct Entry(string Action, Type? PayloadType);

    /// <summary>
    /// Identity comparison, so two routes with equal contents stay distinct.
    /// </summary>
    /// <remarks>
    /// <see cref="RouteEntry"/> is a class with no value equality today, so the
    /// default comparer already does this — the explicit comparer makes the intent
    /// survive someone later turning it into a record, which would silently collapse
    /// two hosts' identical routes into one entry.
    /// </remarks>
    private sealed class ReferenceComparer : IEqualityComparer<RouteEntry>
    {
        public static ReferenceComparer Instance { get; } = new();

        public bool Equals(RouteEntry? x, RouteEntry? y) => ReferenceEquals(x, y);

        public int GetHashCode(RouteEntry obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
