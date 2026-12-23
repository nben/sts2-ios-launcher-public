using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Shared landscape safe-area measurement, container-safe touch hit pads, and reversible font overrides.
/// </summary>
internal static class LandscapeSafeArea
{
    public static readonly string[] RichFontSizeNames =
        ["normal_font_size", "bold_font_size", "bold_italics_font_size", "italics_font_size", "mono_font_size"];

    public static LandscapeSafeBounds Measure(Window root)
    {
        Rect2 canvas = root.GetVisibleRect();
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        Rect2 safe = canvas.Intersection(root.GetFinalTransform().AffineInverse() * display);
        if (!safe.HasArea()) safe = canvas;
        float points = (float)SafeAreaCanvas.ShortEdgePoints();
        // A narrow landscape window letterboxes above and below the game's 4:3 canvas.
        if (root.Size.X > root.Size.Y && root.Size.Y > 0 && canvas.Size.X > canvas.Size.Y)
        {
            float drawnHeight = root.Size.X * canvas.Size.Y / canvas.Size.X;
            if (drawnHeight < root.Size.Y - 1f) points *= drawnHeight / root.Size.Y;
        }
        return LandscapeLayoutMath.ComputeSafeBounds(
            canvas.Size.X,
            canvas.Size.Y,
            safe.Position.X,
            safe.Position.Y,
            safe.End.X,
            safe.End.Y,
            SafeAreaCanvas.SideInset(),
            SafeAreaCanvas.ScreenFit,
            points);
    }

    private readonly record struct PadSpec(
        float CanvasWidth,
        float CanvasHeight,
        bool ClampTopToZero,
        float TopLimit,
        float BottomLimit,
        HashSet<ulong> Holders);

    private static readonly Dictionary<ulong, PadSpec> ActivePadSpecs = new();
    private static readonly HashSet<ulong> WiredTargets = new();
    private static readonly HashSet<(ulong TargetId, ulong AnchorId)> WiredAnchors = new();

    public static void PadPopupButton(Control button, float minimum, HashSet<ulong> targets, HashSet<ulong> holders)
    {
        // A button grows on hover. Removing its pad during that animation would lose the release.
        Vector2 size = button.Scale.Abs() * minimum;
        EnsureHitPad(button, size.X, size.Y, targets, holders);
    }

    /// <summary>
    /// Ensures <paramref name="target"/> has at least <paramref name="canvasWidth"/> x <paramref name="canvasHeight"/>
    /// touchable area on the canvas without resizing its picture. On a container the pad hangs from a descendant that
    /// is not a container, so the container does not lay it out. With <paramref name="clampTopToZero"/> the area never
    /// reaches above canvas y = <paramref name="topLimit"/> and grows downward instead.
    /// </summary>
    public static void EnsureHitPad(
        Control target,
        float canvasWidth,
        float canvasHeight,
        HashSet<ulong> targets,
        HashSet<ulong> holders,
        bool clampTopToZero = false,
        float topLimit = 0f,
        float bottomLimit = float.PositiveInfinity)
    {
        if (!target.IsInsideTree()) return;
        ulong targetId = target.GetInstanceId();
        var spec = new PadSpec(canvasWidth, canvasHeight, clampTopToZero, topLimit, bottomLimit, holders);
        ActivePadSpecs[targetId] = spec;
        targets.Add(targetId);
        WireTargetSignals(target, targetId);
        SyncHitPad(target, targetId, spec);
    }

    private static void WireTargetSignals(Control target, ulong targetId)
    {
        if (!WiredTargets.Add(targetId)) return;
        target.Resized += () => SyncHitPadById(targetId);
        if (target.HasSignal("sort_children"))
            target.Connect("sort_children", Callable.From(() => SyncHitPadById(targetId)));
    }

    private static void SyncHitPadById(ulong targetId)
    {
        if (!ActivePadSpecs.TryGetValue(targetId, out PadSpec spec)) return;
        if (GodotObject.InstanceFromId(targetId) is not Control target || !GodotObject.IsInstanceValid(target))
        {
            ActivePadSpecs.Remove(targetId);
            return;
        }
        SyncHitPad(target, targetId, spec);
    }

    private static void SyncHitPad(Control target, ulong targetId, PadSpec spec)
    {
        if (!target.IsInsideTree() || target.Size.X <= 0.5f || target.Size.Y <= 0.5f) return;
        Transform2D xform = target.GetGlobalTransformWithCanvas();
        Vector2 scale = xform.Scale.Abs();
        if (scale.X < 0.01f || scale.Y < 0.01f) return;

        float canvasTopY = Math.Min(xform.Origin.Y, (xform * new Vector2(target.Size.X, 0f)).Y);
        HitPadGrowth growth = LandscapeLayoutMath.ComputeHitPadGrowth(
            target.Size.X,
            target.Size.Y,
            scale.X,
            scale.Y,
            spec.CanvasWidth,
            spec.CanvasHeight,
            canvasTopY,
            spec.ClampTopToZero,
            spec.TopLimit,
            spec.BottomLimit);
        if (growth.Left <= 0.25f && growth.Top <= 0.25f && growth.Right <= 0.25f && growth.Bottom <= 0.25f)
        {
            PhoneHitArea.Remove(target);
            return;
        }

        if (!PhoneHitArea.IsContainer(target))
        {
            PhoneHitArea.Grow(target, growth.Left, growth.Top, growth.Right, growth.Bottom);
            return;
        }

        if (!TryFindContainerPadAnchor(target, out Control anchor, out Control[] chain)) return;
        var steps = new ControlTransformStep[chain.Length];
        for (int i = 0; i < chain.Length; i++)
        {
            Control c = chain[i];
            steps[i] = new ControlTransformStep(
                c.Position.X,
                c.Position.Y,
                c.PivotOffset.X,
                c.PivotOffset.Y,
                c.Scale.X,
                c.Scale.Y);
        }
        var desired = new LocalRect(-growth.Left, -growth.Top, target.Size.X + growth.Right, target.Size.Y + growth.Bottom);
        if (!LandscapeLayoutMath.TryMapRectToDescendantSpace(desired, steps, out LocalRect localRect)) return;

        Control? pad = PhoneHitArea.GetContainerPad(target);
        if (pad == null || pad.GetParent() != anchor)
        {
            PhoneHitArea.Remove(target);
            pad = new Control
            {
                Name = PhoneHitArea.ContainerPadName,
                MouseFilter = Control.MouseFilterEnum.Pass,
                FocusMode = Control.FocusModeEnum.None,
            };
            anchor.AddChild(pad);
            PhoneHitArea.RegisterContainerPad(target, pad);
        }
        spec.Holders.Add(pad.GetInstanceId());
        for (int i = 0; i < chain.Length; i++)
        {
            ulong nodeId = chain[i].GetInstanceId();
            if (WiredAnchors.Add((targetId, nodeId)))
                chain[i].ItemRectChanged += () => SyncHitPadById(targetId);
        }

        pad.AnchorLeft = 0f;
        pad.AnchorTop = 0f;
        pad.AnchorRight = 0f;
        pad.AnchorBottom = 0f;
        if (!pad.Visible ||
            MathF.Abs(pad.OffsetLeft - localRect.Left) > 0.1f ||
            MathF.Abs(pad.OffsetTop - localRect.Top) > 0.1f ||
            MathF.Abs(pad.OffsetRight - localRect.Right) > 0.1f ||
            MathF.Abs(pad.OffsetBottom - localRect.Bottom) > 0.1f)
        {
            pad.Visible = true;
            pad.OffsetLeft = localRect.Left;
            pad.OffsetTop = localRect.Top;
            pad.OffsetRight = localRect.Right;
            pad.OffsetBottom = localRect.Bottom;
        }
    }

    private static bool TryFindContainerPadAnchor(Control target, out Control anchor, out Control[] chain)
    {
        var queue = new Queue<(Control Node, Control[] Path)>();
        queue.Enqueue((target, Array.Empty<Control>()));
        while (queue.Count > 0)
        {
            (Control current, Control[] path) = queue.Dequeue();
            foreach (Node child in current.GetChildren())
            {
                if (child is not Control control || control.IsQueuedForDeletion() || !control.Visible) continue;
                if (PhoneHitArea.IsPadNode(control)) continue;
                if (control.TopLevel || control.ClipContents || control.MouseFilter == Control.MouseFilterEnum.Stop) continue;
                if (MathF.Abs(control.Scale.X) < 0.01f || MathF.Abs(control.Scale.Y) < 0.01f) continue;

                var nextPath = new Control[path.Length + 1];
                Array.Copy(path, nextPath, path.Length);
                nextPath[path.Length] = control;

                if (!PhoneHitArea.IsContainer(control) && !PortraitAudit.IsTouchTarget(control))
                {
                    anchor = control;
                    chain = nextPath;
                    return true;
                }
                if (PhoneHitArea.IsContainer(control) && !PortraitAudit.IsTouchTarget(control))
                    queue.Enqueue((control, nextPath));
            }
        }
        anchor = null!;
        chain = Array.Empty<Control>();
        return false;
    }

    public static void RemoveHitPads(HashSet<ulong> targets, HashSet<ulong> holders)
    {
        foreach (ulong id in targets)
        {
            ActivePadSpecs.Remove(id);
            if (GodotObject.InstanceFromId(id) is Control target && GodotObject.IsInstanceValid(target))
                PhoneHitArea.Remove(target);
        }
        targets.Clear();

        foreach (ulong id in holders)
        {
            if (GodotObject.InstanceFromId(id) is Control holder &&
                GodotObject.IsInstanceValid(holder) &&
                !holder.IsQueuedForDeletion())
            {
                holder.Visible = false;
                holder.GetParent()?.RemoveChild(holder);
                holder.QueueFree();
            }
        }
        holders.Clear();

        WiredTargets.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        WiredAnchors.RemoveWhere(pair => !GodotObject.IsInstanceIdValid(pair.TargetId) || !GodotObject.IsInstanceIdValid(pair.AnchorId));
        PhoneHitArea.PruneDead();
    }

    public static void SetFontSize(
        Control label,
        int size,
        Dictionary<ulong, (bool HadOverride, int Size)> saved)
    {
        ulong id = label.GetInstanceId();
        if (!saved.ContainsKey(id))
            saved[id] = (label.HasThemeFontSizeOverride("font_size"), label.GetThemeFontSize("font_size"));
        if (label.GetThemeFontSize("font_size") != size)
            label.AddThemeFontSizeOverride("font_size", size);
    }

    /// <summary>The font size at which a label reads at 11 pt or more, at the scale it is drawn.</summary>
    public static int ReadableFontSize(Control label, float targetUnits) =>
        (int)MathF.Ceiling(targetUnits / Math.Max(0.01f, Math.Abs(label.GetGlobalTransformWithCanvas().Scale.Y)));

    /// <summary>
    /// Raises every label under <paramref name="root"/> that is drawn smaller than 11 pt to 11 pt. The game's labels that fit
    /// their text to their box (a MinFontSize and MaxFontSize pair) get limits no smaller than that, or they shrink back.
    /// </summary>
    public static void EnsureReadableText(
        Node root,
        Dictionary<ulong, (bool HadOverride, int Size)> labelSizes,
        Dictionary<ulong, (bool HadOverride, int Size)[]> richSizes,
        Dictionary<ulong, (int Min, int Max)> fontLimits,
        float targetUnits)
    {
        foreach (Node node in root.FindChildren("*", "", recursive: true, owned: false))
            if (node is Label or RichTextLabel)
                EnsureReadableLabel((Control)node, labelSizes, richSizes, fontLimits, targetUnits);
    }

    /// <summary>Raises one label (a <see cref="Label"/> or <see cref="RichTextLabel"/>) to 11 pt, as <see cref="EnsureReadableText"/> does.</summary>
    public static void EnsureReadableLabel(
        Control label,
        Dictionary<ulong, (bool HadOverride, int Size)> labelSizes,
        Dictionary<ulong, (bool HadOverride, int Size)[]> richSizes,
        Dictionary<ulong, (int Min, int Max)> fontLimits,
        float targetUnits)
    {
        int readable = ReadableFontSize(label, targetUnits);
        string sizeName = label is Label ? "font_size" : "normal_font_size";
        if (label.GetThemeFontSize(sizeName) >= readable) return;
        if (label.Get("MinFontSize").VariantType == Variant.Type.Int && label.Get("MaxFontSize").VariantType == Variant.Type.Int)
        {
            int min = label.Get("MinFontSize").AsInt32();
            int max = label.Get("MaxFontSize").AsInt32();
            fontLimits.TryAdd(label.GetInstanceId(), (min, max));
            label.Set("MinFontSize", Math.Max(min, readable));
            label.Set("MaxFontSize", Math.Max(max, readable));
        }
        if (label is Label) SetFontSize(label, readable, labelSizes);
        else SetRichFontSize(label, readable, richSizes);
    }

    public static void RestoreFontLimits(Dictionary<ulong, (int Min, int Max)> fontLimits)
    {
        foreach ((ulong id, (int min, int max)) in fontLimits)
        {
            if (GodotObject.InstanceFromId(id) is not Control label || !GodotObject.IsInstanceValid(label)) continue;
            label.Set("MinFontSize", min);
            label.Set("MaxFontSize", max);
        }
        fontLimits.Clear();
    }

    public static int OriginalFontSize(Control label, Dictionary<ulong, (bool HadOverride, int Size)> saved) =>
        saved.TryGetValue(label.GetInstanceId(), out (bool Had, int Size) kept) ? kept.Size : label.GetThemeFontSize("font_size");

    public static void RestoreFontSizes(Dictionary<ulong, (bool HadOverride, int Size)> saved)
    {
        foreach ((ulong id, (bool had, int size)) in saved)
        {
            if (GodotObject.InstanceFromId(id) is not Control label || !GodotObject.IsInstanceValid(label)) continue;
            if (had) label.AddThemeFontSizeOverride("font_size", size);
            else label.RemoveThemeFontSizeOverride("font_size");
        }
        saved.Clear();
    }

    public static void SetRichFontSize(
        Control label,
        int size,
        Dictionary<ulong, (bool HadOverride, int Size)[]> saved)
    {
        ulong id = label.GetInstanceId();
        if (!saved.ContainsKey(id))
            saved[id] = RichFontSizeNames
                .Select(name => (label.HasThemeFontSizeOverride(name), label.HasThemeFontSizeOverride(name) ? label.GetThemeFontSize(name) : 0))
                .ToArray();
        foreach (string name in RichFontSizeNames)
            if (!label.HasThemeFontSizeOverride(name) || label.GetThemeFontSize(name) != size)
                label.AddThemeFontSizeOverride(name, size);
    }

    public static void RestoreRichFontSizes(Dictionary<ulong, (bool HadOverride, int Size)[]> saved)
    {
        foreach ((ulong id, (bool HadOverride, int Size)[] originals) in saved)
        {
            if (GodotObject.InstanceFromId(id) is not Control label || !GodotObject.IsInstanceValid(label)) continue;
            for (int i = 0; i < RichFontSizeNames.Length; i++)
            {
                if (originals[i].HadOverride) label.AddThemeFontSizeOverride(RichFontSizeNames[i], originals[i].Size);
                else label.RemoveThemeFontSizeOverride(RichFontSizeNames[i]);
            }
        }
        saved.Clear();
    }

    public static void PruneSnapshots(Dictionary<ulong, PortraitControlSnapshot> snapshots)
    {
        foreach (ulong id in snapshots.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList())
            snapshots.Remove(id);
    }
}
