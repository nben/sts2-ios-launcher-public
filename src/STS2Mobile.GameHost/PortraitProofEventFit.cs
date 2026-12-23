using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Simulator proof that opens every event and ancient in landscape, one after another, and checks that the first page's
/// option rows are whole inside the safe area, the text block stays below the relic strip, the description is 11 points or
/// larger, and a description too long to fit scrolls under a finger.
/// </summary>
internal static partial class PortraitProof
{
    private static async Task RunEventsLandscapeAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        var results = new List<string>();
        var failures = new List<string>();

        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Call((Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        Type modelDb = GameType("MegaCrit.Sts2.Core.Models.ModelDb");
        var ids = new List<(string Id, bool Ancient)>();
        foreach (object ev in (IEnumerable)StaticProp(modelDb, "AllEvents")!) ids.Add((EventEntry(ev), false));
        foreach (object ev in (IEnumerable)StaticProp(modelDb, "AllAncients")!) ids.Add((EventEntry(ev), true));

        foreach ((string id, bool ancient) in ids)
        {
            string step = "event-" + id.ToLowerInvariant();
            try
            {
                await RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, [id]);
            }
            catch (Exception error)
            {
                failures.Add(step);
                await TouchStepAsync(tree, step, $"pass=False error={error.GetBaseException().Message}", results);
                continue;
            }
            DismissFtues(tree, Sts2);
            string detail = await MeasureEventOptionsAsync(tree, ancient);
            bool passed = !detail.StartsWith("pass=False", StringComparison.Ordinal);
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, detail, results);
        }

        GD.Print($"Events landscape results: events={ids.Count} failures={failures.Count} [{string.Join(", ", failures)}]");
        if (failures.Count > 0) throw new InvalidOperationException("Event option rows outside the screen: " + string.Join(", ", failures));
    }

    private static string EventEntry(object model) =>
        (string)Prop(Prop(model, "Id")!, "Entry")!;

    private static bool AncientTextFits(Control option)
    {
        if (option.GetNodeOrNull<RichTextLabel>("%Text") is not { } text || text.GetParsedText().Length == 0) return false;
        return text.GetContentHeight() <= text.Size.Y + 1f && CanvasRectOf(option).Grow(1f).Encloses(CanvasRectOf(text));
    }

    /// <summary>
    /// Waits for the event's option rows to settle, then reports where the lowest one ends against the safe bottom. An
    /// event that shows no option rows (a custom screen such as the Crystal Sphere, or a fight) passes as custom.
    /// </summary>
    private static async Task<string> MeasureEventOptionsAsync(SceneTree tree, bool ancient)
    {
        Control? layout = null;
        List<Control> options = [];
        string last = "";
        int still = 0;
        for (int f = 0; f < 420 && still < 20; f++)
        {
            await WaitFramesAsync(tree, 1);
            layout = FindScreen(tree, "NAncientEventLayout") ?? FindScreen(tree, "NEventLayout") ?? FindScreen(tree, "NCombatEventLayout");
            if (ancient && layout != null && f % 40 == 39 &&
                layout.GetType().GetProperty("IsDialogueOnLastLine", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(layout) is not true)
                await TapAsync(tree, new Vector2(1040f, 540f));
            options = layout == null ? [] : Descendants(layout).OfType<Control>()
                .Where(c => c.GetType().Name == "NEventOptionButton" && c.IsVisibleInTree() && !c.IsQueuedForDeletion())
                .ToList();
            string now = string.Join(";", options.Select(CanvasRect));
            still = options.Count > 0 && now == last ? still + 1 : 0;
            last = now;
        }
        if (layout == null || options.Count == 0) return $"pass=True custom layout={layout?.GetType().Name ?? "none"}";

        LandscapeSafeBounds safe = LandscapeSafeArea.Measure(tree.Root);
        List<Rect2> rects = options.Select(CanvasRectOf).ToList();
        float lowest = rects.Max(r => r.End.Y);
        bool inside = rects.All(r => r.Position.Y >= safe.Top - 2f && r.End.Y <= safe.Bottom + 2f &&
                                     r.Position.X >= safe.Left - 2f && r.End.X <= safe.Right + 2f);
        float textTop = float.NaN;
        string description = "";
        bool readable = true, scrollWorks = true;
        if (layout.GetType().Name == "NEventLayout" && layout.GetNodeOrNull<Control>("VBoxContainer") is { } text &&
            layout.GetNodeOrNull<RichTextLabel>("%EventDescription") is { } label)
        {
            textTop = CanvasRectOf(text).Position.Y;
            int font = label.GetThemeFontSize("normal_font_size");
            readable = font >= LandscapeLayoutMath.EventDescriptionMinFontSize;
            bool scrolls = label.ScrollActive && !label.FitContent;
            description = $" descFont={font} width={CanvasRectOf(text).Size.X:F0} scroll={scrolls}";
            if (scrolls)
            {
                // A finger dragged up the description scrolls it toward its end, or all the way when less is hidden.
                VScrollBar bar = label.GetVScrollBar();
                double before = bar.Value, end = bar.MaxValue - bar.Page;
                Rect2 box = CanvasRectOf(label);
                await DragAsync(tree, box.GetCenter() + new Vector2(0f, box.Size.Y * 0.3f), box.GetCenter() - new Vector2(0f, box.Size.Y * 0.3f), steps: 8);
                await WaitFramesAsync(tree, 5);
                scrollWorks = end > before && bar.Value >= Math.Min(before + 20.0, end - 1.0);
                description += $" scrolled={before:F0}->{bar.Value:F0}/{end:F0}";
            }
        }
        bool clearOfRelics = float.IsNaN(textTop) || textTop >= LandscapeLayoutMath.RelicBandBottom - 2f;
        bool labelsFit = !ancient || options.All(AncientTextFits);
        return $"pass={inside && labelsFit && clearOfRelics && readable && scrollWorks} layout={layout.GetType().Name} options={options.Count} labelsFit={labelsFit} " +
               $"lowest={lowest:F0} safeBottom={safe.Bottom:F0} textTop={textTop:F0}{description} settled={still >= 20}";
    }
}
