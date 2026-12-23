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
    /// Graphics settings explanations and scrolling: verifies every explanation subtitle renders at 11 points
    /// or larger with word wrapping and no paginator overlap, and that scrolling reaches the final Reset to
    /// Default row whole inside the scroll clipper in landscape Safe Area, landscape Full Screen, and portrait.
    /// </summary>
    private static async Task RunGraphicsSettingsLandscapeAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        await EnsureSafeAreaAsync(tree, game);
        await OpenGraphicsSettingsAsync(tree, game);
        await WaitFramesAsync(tree, 45);

        Control settings = FindScreen(tree, "NSettingsScreen")
            ?? throw new InvalidOperationException("Settings screen did not open.");

        var results = new List<string>();
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
            if (!passed) failures.Add(step);
        }

        async Task VerifyPanelAsync(string prefix, bool portrait)
        {
            Control scrollbar = settings.GetNode<Control>("ScrollContainer/Scrollbar");
            Vector2 OnTrack(float fraction) => scrollbar.GetGlobalTransformWithCanvas() * (scrollbar.Size * new Vector2(0.5f, fraction));

            string topDetail = DescribeGraphicsExplanations(settings, requireMultiLine: portrait, out bool topOk);
            await Check(prefix + "-top", topOk, $"portrait={portrait} fit={SafeAreaCanvas.ScreenFit} {topDetail}");

            await DragAsync(tree, OnTrack(0.04f), OnTrack(0.99f), 14);
            await WaitFramesAsync(tree, 60);
            string bottomDetail = DescribeGraphicsLastRow(tree.Root, settings, portrait, out bool bottomOk);
            await Check(prefix + "-bottom", bottomOk, $"portrait={portrait} fit={SafeAreaCanvas.ScreenFit} {bottomDetail}");

            await DragAsync(tree, OnTrack(0.99f), OnTrack(0.01f), 14);
            await WaitFramesAsync(tree, 50);

            if (!portrait && settings.GetNodeOrNull<Control>("SettingsTabManager/Input") is { } inputTab &&
                settings.GetNodeOrNull<Control>("SettingsTabManager/Graphics") is { } graphicsTab)
            {
                inputTab.Call("ForceClick");
                await WaitFramesAsync(tree, 30);
                await DragAsync(tree, OnTrack(0.04f), OnTrack(0.99f), 14);
                await WaitFramesAsync(tree, 60);
                string inputDetail = DescribeInputLastRow(tree.Root, settings, out bool inputOk);
                await Check(prefix + "-input-bottom", inputOk, $"fit={SafeAreaCanvas.ScreenFit} {inputDetail}");
                await DragAsync(tree, OnTrack(0.99f), OnTrack(0.01f), 14);
                await WaitFramesAsync(tree, 35);
                graphicsTab.Call("ForceClick");
                await WaitFramesAsync(tree, 30);
            }
        }

        await VerifyPanelAsync("graphics-safe", portrait: false);

        await StepPaginatorAsync(tree, "PhoneScreenFit", 1, expectPortrait: null);
        await WaitFramesAsync(tree, 45);
        await VerifyPanelAsync("graphics-full", portrait: false);

        await StepPaginatorAsync(tree, "PhoneScreenFit", 0, expectPortrait: null);
        await WaitFramesAsync(tree, 35);

        await StepPaginatorAsync(tree, "PhonePortraitMode", 1, expectPortrait: true);
        await WaitFramesAsync(tree, 50);
        await VerifyPanelAsync("graphics-portrait", portrait: true);

        await StepPaginatorAsync(tree, "PhonePortraitMode", 0, expectPortrait: false);
        await WaitFramesAsync(tree, 45);
        string restored = DescribeGraphicsExplanations(settings, requireMultiLine: false, out bool restoredOk);
        await Check("graphics-restored-top", restoredOk, restored);

        GD.Print("Graphics settings landscape results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Graphics settings landscape failed: " + string.Join(", ", failures));
    }

    private static bool IsSettingsSpacer(Control control) =>
        control.Name == "LandscapeScaleSpacer" || control.Name == PortraitLayout.SettingsSpacerName;

    private static float ProofPointsPerUnit(Window root)
    {
        LandscapeSafeBounds screen = LandscapeSafeArea.Measure(root);
        return screen.ShortEdgePoints / Math.Min(screen.CanvasWidth, screen.CanvasHeight);
    }

    private static string DescribeGraphicsExplanations(Control settings, bool requireMultiLine, out bool ok)
    {
        Control content = settings.GetNode<Control>("ScrollContainer/Mask/Clipper/GraphicsSettings/VBoxContainer");
        var rows = content.GetChildren().OfType<Control>()
            .Where(c => c.Visible && !IsSettingsSpacer(c))
            .ToList();
        var subtitles = Descendants(content).OfType<Label>()
            .Where(l => l.Name == "Subtitle" && l.IsVisibleInTree())
            .ToList();

        float pointsPerUnit = ProofPointsPerUnit(settings.GetTree().Root);
        float minPt = float.MaxValue;
        int maxLines = 0;
        bool wrapped = true;
        bool clipped = false;
        bool overlapsPaginator = false;
        bool outsideRow = false;

        foreach (Label sub in subtitles)
        {
            float pt = sub.GetThemeFontSize("font_size") * sub.GetGlobalTransformWithCanvas().Scale.Y * pointsPerUnit;
            minPt = Math.Min(minPt, pt);
            if (sub.AutowrapMode == TextServer.AutowrapMode.Off) wrapped = false;
            int lines = sub.GetLineCount();
            int shownLines = sub.GetVisibleLineCount();
            maxLines = Math.Max(maxLines, lines);
            if (shownLines < lines) clipped = true;

            Control? row = FindRowAncestor(sub, content);
            if (row != null)
            {
                Rect2 subRect = CanvasRectOf(sub);
                Rect2 rowRect = CanvasRectOf(row).Grow(2f);
                if (!rowRect.Encloses(subRect)) outsideRow = true;
                PhoneOptionPaginator? paginator = row.GetChildren().OfType<PhoneOptionPaginator>().FirstOrDefault();
                if (paginator != null && subRect.Intersects(CanvasRectOf(paginator))) overlapsPaginator = true;
            }
        }

        bool rowsOverlap = false;
        for (int i = 1; i < rows.Count; i++)
        {
            if (CanvasRectOf(rows[i - 1]).End.Y > CanvasRectOf(rows[i]).Position.Y + 2f)
            {
                rowsOverlap = true;
                break;
            }
        }

        Control fps = content.GetNode<Control>("MaxFps");
        Rect2 clip = CanvasRectOf(settings.GetNode<Control>("ScrollContainer/Mask/Clipper")).Grow(2f);
        bool fpsVisible = fps.GetNode<RichTextLabel>("Label") is { } caption && caption.IsVisibleInTree() &&
            !string.IsNullOrWhiteSpace(caption.Text) && fps.GetNode<Label>("MaxFpsPaginator/LabelContainer/Mask/Label") is { } value &&
            value.IsVisibleInTree() && !string.IsNullOrWhiteSpace(value.Text) && clip.Encloses(CanvasRectOf(fps));
        bool desktopDropdown = content.GetParent().GetChildren().OfType<Control>()
            .Any(c => c.GetType().Name.EndsWith("Dropdown", StringComparison.Ordinal) && c.IsVisibleInTree());
        bool lineCountOk = !requireMultiLine || maxLines >= 2;
        ok = fpsVisible && !desktopDropdown && subtitles.Count >= 3 && minPt >= 11f && wrapped && lineCountOk && !clipped && !overlapsPaginator && !outsideRow && !rowsOverlap;
        return $"fpsVisible={fpsVisible} desktopDropdown={desktopDropdown} subtitles={subtitles.Count} minPt={minPt:F1}pt maxLines={maxLines} wrapped={wrapped} clipped={clipped} paginatorOverlap={overlapsPaginator} outsideRow={outsideRow} rowsOverlap={rowsOverlap}";
    }

    private static string DescribeGraphicsLastRow(Window root, Control settings, bool portrait, out bool ok)
    {
        Control clipper = settings.GetNode<Control>("ScrollContainer/Mask/Clipper");
        Control content = settings.GetNode<Control>("ScrollContainer/Mask/Clipper/GraphicsSettings/VBoxContainer");
        Control lastRow = content.GetChildren().OfType<Control>()
            .Last(c => c.Visible && !IsSettingsSpacer(c));
        Rect2 clipperRect = CanvasRectOf(clipper).Grow(2f);
        Rect2 lastRect = CanvasRectOf(lastRow);
        bool inClipper = clipperRect.Encloses(lastRect);
        bool aboveBottom = portrait
            ? lastRect.End.Y <= root.GetVisibleRect().Size.Y - 40f
            : lastRect.End.Y <= LandscapeSafeArea.Measure(root).Bottom + 2f;

        float labelPt = 0f;
        if (lastRow.GetNodeOrNull<RichTextLabel>("Label") is { } rtl)
            labelPt = rtl.GetThemeFontSize("normal_font_size") * rtl.GetGlobalTransformWithCanvas().Scale.Y * ProofPointsPerUnit(root);

        ok = lastRow.Name == "ResetGraphics" && inClipper && aboveBottom && labelPt >= 11f;
        return $"last={lastRow.Name} inClipper={inClipper} aboveBottom={aboveBottom} label={labelPt:F1}pt lastRect={lastRect} clipper={clipperRect}";
    }

    private static string DescribeInputLastRow(Window root, Control settings, out bool ok)
    {
        Control clipper = settings.GetNode<Control>("ScrollContainer/Mask/Clipper");
        Control? inputPanel = clipper.GetChildren().OfType<Control>()
            .FirstOrDefault(c => c.GetType().Name == "NInputSettingsPanel");
        Control? content = inputPanel?.GetNodeOrNull<Control>("VBoxContainer") ??
            (inputPanel?.GetType().GetProperty("Content")?.GetValue(inputPanel) as Control);
        if (inputPanel == null || content == null)
        {
            ok = false;
            return "inputPanel=missing";
        }
        Control? lastRow = content.GetChildren().OfType<Control>()
            .LastOrDefault(c => c.Visible && !IsSettingsSpacer(c));
        if (lastRow == null)
        {
            ok = false;
            return "lastRow=missing";
        }
        Rect2 clipperRect = CanvasRectOf(clipper).Grow(2f);
        Rect2 lastRect = CanvasRectOf(lastRow);
        bool inClipper = clipperRect.Encloses(lastRect);
        bool aboveBottom = lastRect.End.Y <= LandscapeSafeArea.Measure(root).Bottom + 2f;
        Control? backBtn = settings.GetNodeOrNull<Control>("BackButton") ?? settings.GetNodeOrNull<Control>("%BackButton");
        Rect2 backRect = backBtn != null && backBtn.IsVisibleInTree() ? CanvasRectOf(backBtn) : default;
        bool clearsBack = !backRect.HasArea() || lastRect.Position.X >= backRect.End.X - 2f || !lastRect.Intersects(backRect);
        ok = inClipper && aboveBottom && clearsBack;
        return $"last={lastRow.Name} inClipper={inClipper} aboveBottom={aboveBottom} clearsBack={clearsBack} lastRect={lastRect} backRect={backRect}";
    }

    private static Control? FindRowAncestor(Node node, Control content)
    {
        for (Node? cur = node; cur != null && cur != content; cur = cur.GetParent())
            if (cur.GetParent() == content && cur is Control row)
                return row;
        return null;
    }
}
