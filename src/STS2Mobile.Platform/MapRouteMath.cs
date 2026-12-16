using System;
using System.Collections.Generic;

namespace STS2Mobile.Platform;

public enum MapLegKind
{
    /// <summary>A leg the player can no longer take.</summary>
    Unreachable,
    /// <summary>A leg already walked: both rooms were visited.</summary>
    Traveled,
    /// <summary>A leg from the current room to a room the player can travel to now.</summary>
    Next,
    /// <summary>A leg further along a route that is still open.</summary>
    Onward,
}

/// <summary>
/// Sorts the Spire Map's path legs by whether the player can still take them, from the rooms' travel states alone:
/// visited rooms and the rooms the game lets the player travel to next.
/// </summary>
public static class MapRouteMath
{
    public static Dictionary<(T From, T To), MapLegKind> ClassifyLegs<T>(
        IEnumerable<(T From, T To)> legs, Func<T, bool> traveled, Func<T, bool> travelable)
        where T : notnull
    {
        var children = new Dictionary<T, List<T>>();
        var all = new List<(T From, T To)>();
        foreach ((T from, T to) in legs)
        {
            all.Add((from, to));
            if (!children.TryGetValue(from, out List<T>? list))
                children[from] = list = new List<T>();
            list.Add(to);
        }

        var reachable = new HashSet<T>();
        var pending = new Stack<T>();
        foreach ((T from, T to) in all)
        {
            if (travelable(from) && reachable.Add(from)) pending.Push(from);
            if (travelable(to) && reachable.Add(to)) pending.Push(to);
        }
        while (pending.Count > 0)
        {
            if (!children.TryGetValue(pending.Pop(), out List<T>? next)) continue;
            foreach (T child in next)
                if (reachable.Add(child)) pending.Push(child);
        }

        var kinds = new Dictionary<(T From, T To), MapLegKind>();
        foreach ((T from, T to) in all)
        {
            kinds[(from, to)] =
                traveled(from) && traveled(to) ? MapLegKind.Traveled
                : traveled(from) && travelable(to) ? MapLegKind.Next
                : reachable.Contains(from) ? MapLegKind.Onward
                : MapLegKind.Unreachable;
        }
        return kinds;
    }
}
