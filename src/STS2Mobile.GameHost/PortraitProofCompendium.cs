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
    private static async Task AuditBestiaryAsync(SceneTree tree, string prefix)
    {
        Control screen = FindScreen(tree, "NBestiary") ?? throw new InvalidOperationException("Bestiary did not open.");
        var sidebar = screen.GetNode<Control>("Sidebar");
        var arrow = sidebar.GetNode<Control>("Content/SelectionArrow");
        var mode = screen.GetNode<Control>("ModeButton");
        var moves = screen.GetNode<Control>("MoveContainer/VBoxContainer/MoveList");
        var rows = sidebar.GetNode("Content/BestiaryList").GetChildren().OfType<Control>()
            .Where(c => c.GetType().Name == "NBestiaryEntry" && c.IsVisibleInTree() && Prop(c, "IsEnabled") is true).ToArray();
        Rect2 view = CanvasRectOf(sidebar).Intersection(ScreenBounds(tree)).Grow(2f);
        Rect2 pointerArea = sidebar.ClipContents ? view : ScreenBounds(tree);
        float points = ProofPointsPerUnit(tree.Root);
        if (rows.Length < 3 || !Separate(rows.Select(CanvasRectOf).ToArray()) ||
            rows.Any(c => CanvasRectOf(c).Size.Y * points < 43.9f))
            throw new InvalidOperationException($"{prefix}bestiary has {rows.Length} selectable rows, first={rows.FirstOrDefault()?.Size}.");
        async Task Select(Control row)
        {
            Rect2 box = CanvasRectOf(row);
            if (!view.Encloses(box)) throw new InvalidOperationException($"{prefix}bestiary row {box} outside {view}.");
            await TapAsync(tree, box.GetCenter());
            await WaitFramesAsync(tree, 48);
            Rect2 pointer = CanvasRectOf(arrow);
            if (!arrow.IsVisibleInTree() || arrow.Modulate.A < 0.9f ||
                Math.Abs(pointer.GetCenter().Y - CanvasRectOf(row).GetCenter().Y) > 2f || !pointerArea.Encloses(pointer))
                throw new InvalidOperationException($"{prefix}bestiary arrow {pointer} did not follow {CanvasRectOf(row)}.");
        }
        await Select(rows[1]);
        await Select(rows[0]);
        var actions = moves.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).Select(CanvasRectOf).ToArray();
        if (actions.Length == 0 || !Separate(actions.Select(a => a.Grow(-0.01f)).ToArray()) || actions.Any(a => a.Intersects(TouchRectOf(mode)) ||
            !ScreenBounds(tree).Grow(1f).Encloses(a) || actions.Length <= 3 && a.Size.Y * points < 43.9f))
            throw new InvalidOperationException($"{prefix}bestiary actions {string.Join(", ", actions)} mode={TouchRectOf(mode)}.");
        await TapAsync(tree, CentreOf(mode));
        await WaitFramesAsync(tree, 45);
        await AuditStepAsync(tree, prefix + "bestiary-stats", null);
        var stats = screen.GetNode<Control>("StatsContainer");
        var filters = stats.GetNode("VBoxContainer/PoolFilters").GetChildren().OfType<Control>()
            .Where(c => c.IsVisibleInTree()).Select(CanvasRectOf).ToArray();
        if (!stats.IsVisibleInTree() || moves.IsVisibleInTree() || CanvasRectOf(stats).Intersects(TouchRectOf(mode)) ||
            filters.Length == 0 || filters.Any(r => Math.Min(r.Size.X, r.Size.Y) * points < 43.9f) ||
            !Separate(filters.Select(r => r.Grow(-0.01f)).ToArray()))
            throw new InvalidOperationException($"{prefix}bestiary stats={CanvasRectOf(stats)} filters={string.Join(", ", filters)}.");
        await TapAsync(tree, CentreOf(mode));
        await WaitFramesAsync(tree, 45);
        if (!moves.IsVisibleInTree()) throw new InvalidOperationException($"{prefix}bestiary did not return to actions.");
        Rect2 rail = CanvasRectOf(sidebar.GetNode<Control>("Scrollbar"));
        Vector2 start = new(rail.GetCenter().X, rail.Position.Y + rail.Size.Y * 0.01f);
        await DragAsync(tree, start, start + new Vector2(0f, rail.Size.Y), 14);
        await WaitFramesAsync(tree, 55);
        await Select(rows[^1]);
        await AuditStepAsync(tree, prefix + "bestiary-last", null);
    }

    private static async Task AuditEpochDetailAsync(SceneTree tree, string prefix)
    {
        var timeline = (Control)StaticProp(GameType(ScreensNs + "Timeline.NTimelineScreen"), "Instance")!;
        var detail = timeline.GetNode<Control>("EpochInspectScreen");
        Rect2 safe = ScreenBounds(tree);
        var complete = Descendants(timeline).OfType<Control>()
            .Where(c => c.GetType().Name == "NEpochSlot" && c.IsVisibleInTree() && Prop(c, "State")?.ToString() == "Complete").ToArray();
        var slot = complete.Where(c => safe.Encloses(CanvasRectOf(c)))
            .MinBy(c => safe.GetCenter().DistanceSquaredTo(CentreOf(c)))
            ?? throw new InvalidOperationException("No completed epoch in view.");
        var close = detail.GetNode<Control>("CloseButton");
        var label = close.GetNode<Label>("CloseLabel");
        var summary = detail.GetNode<Control>("UnlockInfo");
        foreach (string step in new[] { prefix + "epoch-inspect", prefix + "epoch-reopened" })
        {
            await TapAsync(tree, CentreOf(slot));
            await WaitFramesAsync(tree, 85);
            await AuditStepAsync(tree, step, null);
            if (!detail.IsVisibleInTree() || !close.IsVisibleInTree() || Prop(close, "IsEnabled") is not true)
                throw new InvalidOperationException($"{step} did not open a closable detail.");
            Rect2 touch = TouchRectOf(close);
            var body = detail.GetNode<RichTextLabel>("FancyText");
            Rect2 story = CanvasRectOf(body);
            var reward = summary.GetNode<RichTextLabel>("Text");
            void CheckChapter(string chapter)
            {
                Rect2 bounds = CanvasRectOf(body);
                bool fits = ReadableTextFits(body) && safe.Grow(1f).Encloses(bounds) && !bounds.Intersects(touch) &&
                    (!reward.IsVisibleInTree() || reward.GetParsedText().Length == 0 ||
                        ReadableTextFits(reward) && safe.Grow(1f).Encloses(CanvasRectOf(reward)) &&
                        !CanvasRectOf(reward).Intersects(touch) && !CanvasRectOf(reward).Intersects(bounds));
                string sizes = $"story={body.GetThemeFontSize("normal_font_size")} {body.GetContentWidth()}x{body.GetContentHeight()} in {body.Size} reward={reward.GetContentWidth()}x{reward.GetContentHeight()} in {reward.Size}";
                GD.Print($"Portrait proof chapter: {chapter} fits={fits} {sizes}");
                if (!fits) throw new InvalidOperationException($"{chapter} text does not fit. {sizes} body={bounds} reward={CanvasRectOf(reward)} close={touch} safe={safe}");
            }
            CheckChapter(step);
            int font = label.GetThemeFontSize("font_size");
            Vector2 text = label.GetThemeFont("font").GetStringSize(label.Text, fontSize: font);
            bool clear = label.IsVisibleInTree() && !string.IsNullOrWhiteSpace(label.Text) &&
                text.X <= label.Size.X + 1f && text.Y <= label.Size.Y + 1f &&
                CanvasRectOf(close).Grow(2f).Encloses(CanvasRectOf(label)) && story.End.Y <= touch.Position.Y + 1f &&
                (!summary.IsVisibleInTree() || !touch.Intersects(CanvasRectOf(summary))) &&
                safe.Grow(1f).Encloses(touch) && Math.Min(touch.Size.X, touch.Size.Y) * ProofPointsPerUnit(tree.Root) >= 43.9f;
            var next = detail.GetNode<Control>("NextChapterButton");
            var previous = detail.GetNode<Control>("PrevChapterButton");
            var tips = await DrawnTipsFor(tree, slot);
            clear &= tips.All(t => safe.Grow(1f).Encloses(t) && !t.Intersects(CanvasRectOf(next)) &&
                !t.Intersects(CanvasRectOf(previous)) && !t.Intersects(CanvasRectOf(detail.GetNode<Control>("Mask"))));
            if (SafeAreaCanvas.IsPortrait)
            {
                var nav = detail.GetNode<Control>("StoryNav");
                clear &= tips.All(t => t.End.Y < CanvasRectOf(nav).Position.Y);
            }
            GD.Print($"Portrait proof epoch: {step} story={body.GetThemeFontSize("normal_font_size")} summary={CanvasRect(summary)} tips={string.Join(", ", tips)}");
            if (step == prefix + "epoch-inspect" && next.IsVisibleInTree() && Prop(next, "IsEnabled") is true)
            {
                var title = detail.GetNode<Label>("StoryNav/Text/ChapterLabel");
                string original = title.Text;
                await TapAsync(tree, CentreOf(next));
                await WaitFramesAsync(tree, 65);
                await AuditStepAsync(tree, prefix + "epoch-next", null);
                CheckChapter(prefix + "epoch-next");
                if (title.Text == original || !previous.IsVisibleInTree() || Prop(previous, "IsEnabled") is not true)
                    throw new InvalidOperationException($"{step} did not advance to another chapter.");
                await TapAsync(tree, CentreOf(previous));
                await WaitFramesAsync(tree, 65);
                if (title.Text != original)
                    throw new InvalidOperationException($"{step} did not return to {original}.");
            }
            await TapAsync(tree, touch.GetCenter());
            await WaitFramesAsync(tree, 50);
            if (!clear || detail.IsVisibleInTree())
                throw new InvalidOperationException($"{step} Close clear={clear} closed={!detail.IsVisibleInTree()} touch={touch} story={story} font={font} text={text} label={label.Size}");
        }
        if (SafeAreaCanvas.IsPortrait) await AuditTimelineDragAsync(tree, detail, close, complete);
    }

    private static async Task AuditTimelineDragAsync(SceneTree tree, Control detail, Control close, Control[] complete)
    {
        Rect2 safe = ScreenBounds(tree);
        var hidden = complete.Where(c => !safe.Intersects(CanvasRectOf(c))).ToArray();
        if (hidden.Length == 0) return;
        Vector2 center = safe.GetCenter();
        float direction = hidden.Any(c => CentreOf(c).X > center.X) ? 1f : -1f;
        Vector2 offset = new(safe.Size.X * 0.35f * direction, 0f);
        float before = CentreOf(complete[0]).X;
        await DragAsync(tree, center + offset, center - offset, 18);
        await WaitFramesAsync(tree, 60);
        await AuditStepAsync(tree, "timeline-scrolled", null);
        float after = CentreOf(complete[0]).X;
        var slot = hidden.Where(c => safe.Encloses(CanvasRectOf(c))).MinBy(c => center.DistanceSquaredTo(CentreOf(c)))
            ?? throw new InvalidOperationException($"Timeline drag did not reveal a completed epoch: {before} to {after}.");
        await TapAsync(tree, CentreOf(slot));
        await WaitFramesAsync(tree, 85);
        await AuditStepAsync(tree, "epoch-after-drag", null);
        string? expected = Prop(Field(slot, "model")!, "Description")?.ToString();
        if (!detail.IsVisibleInTree() || string.IsNullOrEmpty(expected) || detail.GetNode<RichTextLabel>("FancyText").Text != expected)
            throw new InvalidOperationException("The selected epoch's story did not open after scrolling.");
        await TapAsync(tree, CentreOf(close));
        await WaitFramesAsync(tree, 50);
        float start = CentreOf(complete[0]).X;
        await DragAsync(tree, center - offset, center + offset, 18);
        await WaitFramesAsync(tree, 60);
        if (detail.IsVisibleInTree() || (CentreOf(complete[0]).X - start) * direction < 1f)
            throw new InvalidOperationException("The timeline did not scroll back after closing the story.");
    }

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
        await Check("compendium-layout", layoutOk && CompendiumTextClear(compendium), layoutDetail);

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
            if (dest != null && screenName == "NRelicCollection")
            {
                var view = dest.GetNode<Control>("ScreenContents");
                var track = view.GetNode<Control>("Scrollbar");
                Rect2 rail = CanvasRectOf(track);
                Vector2 along = new(0f, rail.Size.Y * 0.49f);
                await DragAsync(tree, rail.GetCenter() - along, rail.GetCenter() + along, 14);
                await WaitFramesAsync(tree, 50);
                Rect2 clip = CanvasRectOf(view);
                Rect2 last = Descendants(view).OfType<Control>()
                    .Where(c => c.GetType().Name == "NRelicCollectionEntry" && c.IsVisibleInTree())
                    .Select(TouchRectOf).OrderBy(r => r.End.Y).LastOrDefault();
                Rect2 backArea = TouchRectOf(dest.GetNode<Control>("BackButton"));
                bool fits = last.HasArea() && clip.Grow(2f).Encloses(last) && clip.End.Y <= backArea.Position.Y + 1f;
                await Check("compendium-last-relic", fits, $"last={last} clip={clip} back={backArea}");
            }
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

    private static bool CompendiumTextClear(Control compendium)
    {
        float hud = PortraitLayout.VisibleRunHeight(compendium.GetWindow());
        if (hud > 0f) hud += PortraitLayout.ComputeCapHeight(compendium.GetWindow());
        var entries = Descendants(compendium).OfType<Control>().Where(c => c.IsVisibleInTree() &&
            c.Name.ToString() is "CardLibraryButton" or "RelicCollectionButton" or "PotionLabButton" or "BestiaryButton").ToArray();
        foreach (Control entry in entries)
        {
            var text = entry.GetNode<RichTextLabel>("Description");
            var title = entry.GetNode<Label>("Title");
            var image = entry.GetNodeOrNull<Control>("SubmenuPortrait") ?? entry.GetNode<Control>("Icon");
            Rect2 art = CanvasRectOf(image);
            if (image.GetNodeOrNull<Control>("Frame") is { } frame) art = art.Merge(CanvasRectOf(frame));
            float textHeight = text.GetContentHeight() * text.GetGlobalTransformWithCanvas().Scale.Y;
            float start = CanvasRectOf(text).GetCenter().Y - textHeight / 2f;
            if (CanvasRectOf(title).Position.Y < hud || art.End.Y > start + 1f ||
                start + textHeight > CanvasRectOf(entry).End.Y + 1f || text.GetContentHeight() > text.Size.Y + 2f)
                throw new InvalidOperationException($"{entry.Name} title={CanvasRect(title)} art={art} text={start}..{start + textHeight} hud={hud}");
        }
        return entries.Length >= 3;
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

        float pointsPerUnit = ProofPointsPerUnit(cardLib.GetWindow());
        float Points(float units) => units * pointsPerUnit;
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
