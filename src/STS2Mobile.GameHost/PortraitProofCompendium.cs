using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    /// <summary>
    /// Portrait compendium layout and navigation: checks that the three illustrated categories stack into
    /// rows with wrapped descriptions at 11 points or larger and Character Stats sits on its own row clear
    /// of Back, then taps all four destinations and Back in turn.
    /// </summary>
    private static async Task RunCompendiumPortraitAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object menu = game.MainMenu ?? throw new InvalidOperationException("Main menu is not ready.");
        Call(menu, "OpenCompendiumSubmenu");
        await WaitFramesAsync(tree, 50);

        Control compendium = FindScreen(tree, "NCompendiumSubmenu")
            ?? throw new InvalidOperationException("Compendium submenu did not open.");
        Vector2 canvas = tree.Root.GetVisibleRect().Size;

        var results = new List<string>();
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) failures.Add(step);
        }

        Control cardLib = FindCompendiumButton(compendium, "CardLibraryButton");
        Control relicCol = FindCompendiumButton(compendium, "RelicCollectionButton");
        Control potionLab = FindCompendiumButton(compendium, "PotionLabButton");
        Control stats = FindCompendiumButton(compendium, "StatisticsButton");
        Control back = compendium.GetNode<Control>("BackButton");

        string layoutDetail = DescribeCompendiumLayout(canvas, cardLib, relicCol, potionLab, stats, back, out bool layoutOk);
        await Check("compendium-layout", layoutOk, layoutDetail);

        (string Step, Control Button, string ScreenName)[] destinations =
        [
            ("compendium-card-library", cardLib, "NCardLibrary"),
            ("compendium-relic-collection", relicCol, "NRelicCollection"),
            ("compendium-potion-lab", potionLab, "NPotionLab"),
            ("compendium-stats", stats, "NStatsScreen"),
        ];

        foreach ((string step, Control button, string screenName) in destinations)
        {
            await TapAsync(tree, VisibleCentreOf(button, canvas));
            await WaitFramesAsync(tree, 55);
            Control? dest = FindScreen(tree, screenName);
            bool opened = dest != null && dest.IsVisibleInTree();
            await Check(step, opened, $"screen={screenName} open={opened}");
            if (dest != null && dest.GetNodeOrNull<Control>("BackButton") is { } destBack)
            {
                await TapAsync(tree, VisibleCentreOf(destBack, canvas));
                await WaitFramesAsync(tree, 50);
            }
            bool returned = compendium.IsVisibleInTree() && FindScreen(tree, screenName)?.IsVisibleInTree() != true;
            if (!returned) failures.Add(step + "-return");
            results.Add($"{step}-return:pass={returned}");
        }

        await TapAsync(tree, VisibleCentreOf(back, canvas));
        await WaitFramesAsync(tree, 50);
        bool closedToMenu = !compendium.IsVisibleInTree() && game.MainMenu?.IsVisibleInTree() == true;
        await Check("compendium-back", closedToMenu, $"compendiumVisible={compendium.IsVisibleInTree()} mainMenuVisible={game.MainMenu?.IsVisibleInTree() == true}");

        GD.Print("Compendium portrait results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Compendium portrait failed: " + string.Join(", ", failures));
    }

    private static Control FindCompendiumButton(Control compendium, string name) =>
        compendium.GetNodeOrNull<Control>(name)
        ?? compendium.GetNodeOrNull<Control>("MarginContainer/VBoxContainer/TopRow/" + name)
        ?? compendium.GetNodeOrNull<Control>("MarginContainer/VBoxContainer/BottomRow/" + name)
        ?? throw new InvalidOperationException($"Compendium button not found: {name}");

    private static Vector2 VisibleCentreOf(Control control, Vector2 canvas)
    {
        Rect2 rect = CanvasRectOf(control);
        Rect2 screen = new(Vector2.Zero, canvas);
        Rect2 visible = rect.Intersection(screen);
        return visible.HasArea() ? visible.GetCenter() : rect.GetCenter();
    }

    private static string DescribeCompendiumLayout(
        Vector2 canvas,
        Control cardLib,
        Control relicCol,
        Control potionLab,
        Control stats,
        Control back,
        out bool ok)
    {
        Rect2 cardRect = CanvasRectOf(cardLib);
        Rect2 relicRect = CanvasRectOf(relicCol);
        Rect2 potionRect = CanvasRectOf(potionLab);
        Rect2 statsRect = CanvasRectOf(stats);
        Rect2 backRect = CanvasRectOf(back);
        Rect2 screenRect = new(Vector2.Zero, canvas);

        bool allVisible = cardLib.IsVisibleInTree() && relicCol.IsVisibleInTree() && potionLab.IsVisibleInTree()
            && stats.IsVisibleInTree() && back.IsVisibleInTree();
        bool inBounds = screenRect.Encloses(cardRect) && screenRect.Encloses(relicRect)
            && screenRect.Encloses(potionRect) && screenRect.Encloses(statsRect);
        bool rowOneNoOverlap = !cardRect.Intersects(relicRect);
        bool stacked = potionRect.Position.Y >= Math.Max(cardRect.End.Y, relicRect.End.Y) - 1f
            && !potionRect.Intersects(cardRect) && !potionRect.Intersects(relicRect);
        bool statsOwnRow = statsRect.Position.Y >= potionRect.End.Y - 1f
            && !statsRect.Intersects(potionRect)
            && statsRect.End.Y <= backRect.Position.Y - 4f
            && !statsRect.Intersects(backRect);

        float Points(float units) => units / LandscapeLayoutMath.UnitsPerPoint;
        float minTargetPt = new[] { cardRect, relicRect, potionRect, statsRect }
            .Select(r => Points(Math.Min(r.Size.X, r.Size.Y))).Min();

        float minDescPt = float.MaxValue;
        float minTitlePt = float.MaxValue;
        bool descFits = true;
        foreach (Control card in new[] { cardLib, relicCol, potionLab })
        {
            RichTextLabel desc = card.GetNode<RichTextLabel>("Description");
            float descPt = Points(desc.GetThemeFontSize("normal_font_size") * desc.GetGlobalTransformWithCanvas().Scale.Y);
            minDescPt = Math.Min(minDescPt, descPt);
            if (desc.GetContentHeight() > desc.Size.Y + 2f) descFits = false;

            Label title = card.GetNode<Label>("Title");
            float titlePt = Points(title.GetThemeFontSize("font_size") * title.GetGlobalTransformWithCanvas().Scale.Y);
            minTitlePt = Math.Min(minTitlePt, titlePt);
        }
        Label statsLabel = stats.GetNode<Label>("Label");
        float statsPt = Points(statsLabel.GetThemeFontSize("font_size") * statsLabel.GetGlobalTransformWithCanvas().Scale.Y);

        ok = allVisible && inBounds && rowOneNoOverlap && stacked && statsOwnRow
            && minTargetPt >= 44f - 0.01f && minDescPt >= 11f && minTitlePt >= 11f && statsPt >= 11f && descFits;
        return $"visible={allVisible} inBounds={inBounds} stacked={stacked} statsRow={statsOwnRow} minTarget={minTargetPt:F1}pt desc={minDescPt:F1}pt title={minTitlePt:F1}pt stats={statsPt:F1}pt descFits={descFits} statsBottom={statsRect.End.Y:F0} backTop={backRect.Position.Y:F0}";
    }
}
