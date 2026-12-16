using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunModeMenusPortraitAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        Call(game.MainMenu ?? throw new InvalidOperationException("Main menu missing."), "OpenSingleplayerSubmenu");
        await WaitFramesAsync(tree, 60);
        var chooser = FindScreen(tree, "NSingleplayerSubmenu") ?? throw new InvalidOperationException("Singleplayer did not open.");
        var scroll = chooser.GetNode<ScrollContainer>(PortraitSubmenuLayout.ModeScrollName);
        var column = scroll.GetNode<VBoxContainer>("Modes");
        var back = chooser.GetNode<Control>("BackButton");
        var canvas = tree.Root.GetVisibleRect().Size;
        var results = new List<string>();
        var failures = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            if (!passed) failures.Add(step + " " + detail);
            await TouchStepAsync(tree, step, $"pass={passed} {detail}", results);
        }

        (string Name, string Screen)[] destinations = [
            ("StandardButton", "NCharacterSelectScreen"), ("DailyButton", "NDailyRunScreen"),
            ("BlitzButton", "NBlitzScreen"), ("DreadButton", "NDreadScreen"), ("CustomRunButton", "NCustomRunScreen"),
        ];
        bool hasBlitz = Sts2.GetType(ScreensNs + "Blitz.NBlitzScreen") != null;
        var expected = destinations.Where(d => hasBlitz || d.Name is not ("BlitzButton" or "DreadButton")).ToList();
        var modes = column.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToList();
        var viewport = CanvasRectOf(scroll);
        bool order = modes.Select(c => c.Name.ToString()).SequenceEqual(expected.Select(d => d.Name));
        bool rowsFit = modes.All(button =>
        {
            Rect2 row = CanvasRectOf(button);
            var title = button.GetNode<Label>("Title");
            var body = button.GetNode<RichTextLabel>("Description");
            var art = button.GetNodeOrNull<Control>("SubmenuPortrait") ?? button.GetNode<Control>("Icon");
            float fontPoints = body.GetThemeFontSize("normal_font_size") * body.GetGlobalTransformWithCanvas().Y.Length() * 375f / canvas.X;
            return row.Size.X >= canvas.X * 0.85f && row.Position.X >= -1 && row.End.X <= canvas.X + 1 &&
                art.IsVisibleInTree() && row.Grow(1f).Encloses(CanvasRectOf(body)) && !CanvasRectOf(art).Intersects(CanvasRectOf(title)) &&
                !CanvasRectOf(title).Intersects(CanvasRectOf(body)) && title.Text.Length > 0 && body.GetParsedText().Length > 0 &&
                body.GetContentHeight() <= body.Size.Y + 1f && fontPoints >= 12f;
        });
        await Check("mode-chooser", order && rowsFit && viewport.End.Y < CanvasRectOf(back).Position.Y,
            $"offered={string.Join(",", modes.Select(c => c.Name))} rowsFit={rowsFit} bottom={viewport.End.Y:F0} back={CanvasRectOf(back).Position.Y:F0}");
        if (!order) throw new InvalidOperationException("The mode menu proof needs a profile with all supported modes unlocked.");
        if (scroll.GetVScrollBar().MaxValue > scroll.GetVScrollBar().Page + 1)
        {
            var distance = new Vector2(0, viewport.Size.Y * 0.23f);
            await DragAsync(tree, viewport.GetCenter() + distance, viewport.GetCenter() - distance, 12);
            await WaitFramesAsync(tree, 45);
            await Check("mode-chooser-scrolled", scroll.ScrollVertical > 0 && FindScreen(tree, "NSingleplayerSubmenu") == chooser,
                $"scroll={scroll.ScrollVertical}");
        }

        foreach ((string name, string type) in expected)
        {
            var button = column.GetNode<Control>(name);
            scroll.EnsureControlVisible(button);
            await WaitFramesAsync(tree, 6);
            await TapAsync(tree, CanvasRectOf(button).Intersection(viewport).GetCenter());
            await WaitFramesAsync(tree, 65);
            var dest = FindScreen(tree, type) ?? throw new InvalidOperationException($"A tap on {name} did not open {type}.");
            var intro = FindScreen(tree, "NBlitzInfoDisclaimer") ?? FindScreen(tree, "NDreadInfoDisclaimer");
            if (intro?.GetNodeOrNull<Control>("Image/ConfirmButton") is { } acknowledge)
            {
                await TapAsync(tree, VisibleCentreOf(acknowledge, canvas));
                await WaitFramesAsync(tree, 50);
            }
            bool visible = true;
            string detail = type;
            if (name == "DailyButton")
            {
                var heading = dest.GetNode<Label>("ChallengeContainer/ModifiersLabel");
                var modifiers = dest.GetNode<VBoxContainer>("ChallengeContainer/ModifiersContainer");
                var first = modifiers.GetNode<Control>("ModifierContainer1");
                var firstText = first.GetNode<RichTextLabel>("Description");
                for (int i = 0; i < 24 && (!first.IsVisibleInTree() || firstText.GetParsedText().Length == 0); i++)
                    await WaitFramesAsync(tree, 5);
                float headingBottom = CanvasRectOf(heading).End.Y;
                float firstTop = Math.Min(CanvasRectOf(first.GetNode<Control>("Icon")).Position.Y, CanvasRectOf(firstText).Position.Y);
                float lastBottom = modifiers.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree())
                    .Select(c => CanvasRectOf(c).End.Y).DefaultIfEmpty(float.MaxValue).Max();
                float boardTop = CanvasRectOf(dest.GetNode<Control>("Leaderboards")).Position.Y;
                visible = first.IsVisibleInTree() && firstText.GetParsedText().Length > 0 && firstTop > headingBottom && lastBottom < boardTop;
                detail += $" headingBottom={headingBottom:F0} firstModifier={firstTop:F0} lastBottom={lastBottom:F0} boardTop={boardTop:F0}";
            }
            if (dest.GetNodeOrNull<Label>("Disclaimer") is { } warning)
            {
                var rect = CanvasRectOf(warning);
                Control content = name == "DailyButton" ? dest.GetNode<Control>("Leaderboards") : dest.GetNode<Control>("RightContainer/ModifiersList");
                float contentBottom = CanvasRectOf(content).End.Y;
                float navTop = Math.Min(CanvasRectOf(dest.GetNode<Control>("BackButton")).Position.Y,
                    CanvasRectOf(dest.GetNode<Control>("ConfirmButton")).Position.Y);
                visible &= warning.IsVisibleInTree() && warning.Text.Length > 0 && warning.GetMinimumSize().Y <= warning.Size.Y + 1f &&
                    contentBottom < rect.Position.Y && rect.End.Y < navTop && tree.Root.GetVisibleRect().Encloses(rect);
                detail += $" warning={rect} lines={warning.GetLineCount()} contentBottom={contentBottom:F0} navTop={navTop:F0}";
            }
            if (name == "CustomRunButton")
            {
                var seed = dest.GetNode<LineEdit>("%SeedInput");
                Rect2 seedRow = CanvasRectOf((Control)seed.GetParent());
                Rect2 modifiers = CanvasRectOf(dest.GetNode<Control>("RightContainer/HBoxContainer"));
                visible &= seed.IsVisibleInTree() && tree.Root.GetVisibleRect().Encloses(seedRow) && seedRow.End.Y < modifiers.Position.Y;
                detail += $" seedBottom={seedRow.End.Y:F0} modifiersTop={modifiers.Position.Y:F0}";
            }
            string step = "mode-" + name.Replace("Button", "", StringComparison.Ordinal).Replace("Run", "", StringComparison.Ordinal).ToLowerInvariant();
            await Check(step, visible, detail);
            await TapAsync(tree, VisibleCentreOf(dest.GetNode<Control>("BackButton"), canvas));
            await WaitFramesAsync(tree, 55);
            if (FindScreen(tree, "NSingleplayerSubmenu") != chooser || FindScreen(tree, type) != null)
                throw new InvalidOperationException($"Back from {type} did not return to the mode chooser.");
        }
        await TapAsync(tree, VisibleCentreOf(back, canvas));
        await WaitFramesAsync(tree, 50);
        await Check("mode-back", FindScreen(tree, "NSingleplayerSubmenu") == null && game.MainMenu?.IsVisibleInTree() == true, "main menu");
        GD.Print("Mode menu proof: " + string.Join(", ", results));
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(", ", failures));
    }
}
