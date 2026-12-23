using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Makes the Spire Map's routes the player can still take stand out on a phone. The game draws every leg it has not
/// walked in one colour close to the map's own, so on a small screen an open fork and a branch left behind look the same.
/// Legs still open are drawn darker and with larger dots (the legs to the next rooms the largest), and legs the player
/// can no longer reach are faded; walked legs keep the game's look. Only the dots' colour and size change, never the
/// rooms or their touch areas. The current room marker follows its point when the map changes size.
/// </summary>
internal static class MapRouteContrast
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float OpenDarken = 0.35f;
    private const float NextDotScale = 1.6f;
    private const float OnwardDotScale = 1.3f;
    private const float UnreachableAlpha = 0.4f;
    // Room states are read by reflection; every fourth frame is soon enough for the map's open and travel animations.
    private const ulong CheckEveryFrames = 4;

    private readonly record struct Restyled(TextureRect Dot, Color Colour, Vector2 Scale, Vector2 Pivot, Color AppliedColour, Vector2 AppliedScale);

    private static readonly List<Restyled> RestyledDots = new();
    private static int _signature;
    private static PropertyInfo? _stateProperty;
    private static object? _traveledState;
    private static object? _travelableState;

    public static void Apply(Control map)
    {
        if (Engine.GetProcessFrames() % CheckEveryFrames != 0) return;
        Type type = map.GetType();
        if (type.GetField("_paths", Private)?.GetValue(map) is not IDictionary paths || paths.Count == 0) return;
        if (type.GetField("_mapPointDictionary", Private)?.GetValue(map) is not IDictionary points || points.Count == 0) return;
        AlignMarker(map, points);
        if (!FindStates(points)) return;

        var traveled = new HashSet<object>();
        var travelable = new HashSet<object>();
        var signature = new HashCode();
        foreach (DictionaryEntry entry in points)
        {
            object? state = _stateProperty!.GetValue(entry.Value);
            if (Equals(state, _traveledState)) traveled.Add(entry.Key);
            else if (Equals(state, _travelableState)) travelable.Add(entry.Key);
            signature.Add(state);
        }
        foreach (DictionaryEntry entry in paths)
        {
            if (entry.Value is IReadOnlyList<TextureRect> { Count: > 0 } dots)
            {
                signature.Add(dots[0].GetInstanceId());
                break;
            }
        }
        signature.Add(paths.Count);
        int hash = signature.ToHashCode();
        if (hash == _signature) return;
        _signature = hash;

        Restore();
        var legs = new List<(object From, object To)>();
        foreach (object key in paths.Keys)
            if (key is ITuple { Length: 2 } leg && leg[0] is { } from && leg[1] is { } to)
                legs.Add((from, to));
        Dictionary<(object From, object To), MapLegKind> kinds =
            MapRouteMath.ClassifyLegs(legs, traveled.Contains, travelable.Contains);
        foreach (DictionaryEntry entry in paths)
        {
            if (entry.Key is not ITuple { Length: 2 } leg || leg[0] is not { } from || leg[1] is not { } to) continue;
            if (entry.Value is not IReadOnlyList<TextureRect> dots) continue;
            MapLegKind kind = kinds[(from, to)];
            if (kind == MapLegKind.Traveled) continue;
            foreach (TextureRect dot in dots)
                Restyle(dot, kind);
        }
    }

    private static void AlignMarker(Control map, IDictionary points)
    {
        if (!map.IsVisibleInTree() || map.GetNodeOrNull<Control>("TheMap/MapMarker") is not { Visible: true } marker ||
            map.GetType().GetProperty("IsTraveling")?.GetValue(map) is true) return;
        object? manager = map.GetType().Assembly.GetType("MegaCrit.Sts2.Core.Runs.RunManager")?.GetProperty("Instance")?.GetValue(null);
        object? run = manager?.GetType().GetMethod("DebugOnlyGetState")?.Invoke(manager, null);
        if (run?.GetType().GetProperty("CurrentMapCoord")?.GetValue(run) is not { } current ||
            points[current] is not Control point || point.GetType().Name != "NNormalMapPoint") return;
        // The marker's tween can finish at its absolute destination from the previous orientation.
        // Leave the normal 25-unit bounce alone.
        Vector2 target = point.Position + new Vector2((point.Size.X - marker.Size.X) * 0.5f, -35f);
        if (marker.Position.DistanceTo(target) > point.Size.Y) marker.Position = target;
    }

    private static bool FindStates(IDictionary points)
    {
        if (_stateProperty != null) return true;
        foreach (object? point in points.Values)
        {
            PropertyInfo? property = point?.GetType().GetProperty("State");
            if (property == null || !property.PropertyType.IsEnum) return false;
            _stateProperty = property;
            _traveledState = Enum.Parse(property.PropertyType, "Traveled");
            _travelableState = Enum.Parse(property.PropertyType, "Travelable");
            return true;
        }
        return false;
    }

    private static void Restyle(TextureRect dot, MapLegKind kind)
    {
        if (!GodotObject.IsInstanceValid(dot)) return;
        Color colour = dot.Modulate;
        Vector2 scale = dot.Scale;
        Vector2 pivot = dot.PivotOffset;
        (Color applied, float grow) = kind switch
        {
            MapLegKind.Next => (colour.Darkened(OpenDarken), NextDotScale),
            MapLegKind.Onward => (colour.Darkened(OpenDarken), OnwardDotScale),
            _ => (new Color(colour.R, colour.G, colour.B, colour.A * UnreachableAlpha), 1f),
        };
        dot.Modulate = applied;
        if (grow != 1f)
        {
            dot.PivotOffset = dot.Size * 0.5f;
            dot.Scale = scale * grow;
        }
        RestyledDots.Add(new Restyled(dot, colour, scale, pivot, applied, dot.Scale));
    }

    /// <summary>
    /// Puts back the dots this changed, except where the game has drawn over them since (its travel animation inks the
    /// walked leg), so the game's own changes are kept.
    /// </summary>
    private static void Restore()
    {
        foreach (Restyled record in RestyledDots)
        {
            TextureRect dot = record.Dot;
            if (!GodotObject.IsInstanceValid(dot)) continue;
            if (dot.Modulate != record.AppliedColour || dot.Scale != record.AppliedScale) continue;
            dot.Modulate = record.Colour;
            dot.Scale = record.Scale;
            dot.PivotOffset = record.Pivot;
        }
        RestyledDots.Clear();
    }

    public static void PruneDead()
    {
        if (RestyledDots.RemoveAll(record => !GodotObject.IsInstanceValid(record.Dot)) > 0)
            _signature = 0;
    }
}
