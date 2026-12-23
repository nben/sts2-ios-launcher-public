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
    private static async Task RunModeRotationAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object stack = Prop(game.MainMenu!, "SubmenuStack")!;
        var results = new List<string>();
        var failures = new List<string>();
        string[]? original = null;
        await EnsureSafeAreaAsync(tree, game);
        foreach (string phase in new[] { "landscape", "portrait", "restored", "full" })
        {
            if (phase == "portrait") await EnsurePortraitAsync(tree, game);
            if (phase == "restored") await EnsureLandscapeAsync(tree, game);
            if (phase == "full") await SetScreenFitFromMenuAsync(tree, game, 1);
            PushType(stack, "MainMenu.NMultiplayerHostSubmenu");
            await WaitFramesAsync(tree, 65);
            Control host = FindScreen(tree, "NMultiplayerHostSubmenu") ?? throw new InvalidOperationException("Missing Host screen.");
            Control row = host.GetNodeOrNull<Control>(PortraitSubmenuLayout.ModeScrollName + "/Modes") is { } column && column.IsVisibleInTree()
                ? column : host.GetNodeOrNull<Control>("ButtonContainer") ?? host.GetNodeOrNull<Control>("PhoneModeRow") ?? host;
            var buttons = row.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree() && c.HasNode("Description")).ToArray();
            string[] modes = buttons.Select(c => c.Name.ToString()).ToArray();
            original ??= modes;
            bool order = modes.Length >= 3 && modes.SequenceEqual(original) &&
                buttons.All(c => CanvasRectOf(c).Position.X >= -1 && CanvasRectOf(c).End.X <= tree.Root.GetVisibleRect().End.X + 1);
            string measurements = "";
            bool fits = SafeAreaCanvas.IsPortrait || ModeCardsReadable(buttons, host.GetNodeOrNull<Control>("BackButton"),
                LandscapeSafeArea.Measure(tree.Root), out measurements);
            await TouchStepAsync(tree, phase + "-host", $"pass={order && fits} modes={string.Join(",", modes)} {measurements}", results);
            if (!order || !fits) failures.Add(phase + "-host");
            PopAll(stack);
            await WaitFramesAsync(tree, 30);
            if (phase == "restored") continue;
            if (!SafeAreaCanvas.IsPortrait)
            {
                var custom = (Control)Call(stack, "GetSubmenuType", GameType(ScreensNs + "CustomRun.NCustomRunScreen"))!;
                Call(custom, "InitializeSingleplayer");
                Call(stack, "Push", custom);
                await WaitFramesAsync(tree, 65);
                string step = phase + "-custom";
                await AuditStepAsync(tree, step, null);
                CheckLandscapeCustom(tree, custom, step);
                await CheckAscensionOptionsAsync(tree, custom, step);
                await CheckCustomControlsAsync(tree, custom, step);
                PopAll(stack);
                await WaitFramesAsync(tree, 30);
            }
            if (Sts2.GetType(ScreensNs + "Blitz.NBlitzScreen") == null) continue;
            foreach (string mode in new[] { "Blitz", "Dread" })
            {
                string type = $"N{mode}Screen";
                var screen = (Control)Call(stack, "GetSubmenuType", GameType(ScreensNs + mode + "." + type))!;
                Call(screen, "InitializeSingleplayer");
                Call(stack, "Push", screen);
                await WaitFramesAsync(tree, 90);
                if (FindScreen(tree, $"N{mode}InfoDisclaimer") == null)
                {
                    await TapAsync(tree, CentreOf(screen.GetNode<Control>($"%{mode}InfoButton")));
                    await WaitFramesAsync(tree, 90);
                }
                if (FindScreen(tree, $"N{mode}InfoDisclaimer") is { } intro)
                {
                    if (intro.GetNodeOrNull<Control>("Image/RightList/Ascension10") is { } last)
                        for (int i = 0; i < 80 && last.Modulate.A < 0.99f; i++) await WaitFramesAsync(tree, 5);
                    var rules = Descendants(intro).OfType<RichTextLabel>().Where(c => c.Name.ToString().StartsWith("Ascension", StringComparison.Ordinal)).ToList();
                    Control confirm = intro.GetNode<Control>("Image/ConfirmButton");
                    await CheckRules(phase);
                    if (phase is "landscape" or "full")
                    {
                        var art = screen.GetNodeOrNull<Control>("AnimatedBg") ?? screen.GetNodeOrNull<Control>("%AnimatedBg");
                        var scale = art?.Scale;
                        await RotateAndReturn("");
                        if (scale.HasValue && art!.Scale.DistanceTo(scale.Value) > 0.01f)
                        {
                            // The game first sizes its background for the window on a resize.
                            Vector2 sized = art.Scale;
                            await RotateAndReturn("-again");
                            if (art.Scale.DistanceTo(sized) > 0.01f)
                                failures.Add($"{mode} background {scale} to {sized} to {art.Scale}");
                        }

                        async Task RotateAndReturn(string suffix)
                        {
                            if (phase == "full") suffix += "-full";
                            PortraitLayout.Current!.Apply(tree, true);
                            await WaitFramesAsync(tree, 80);
                            await CheckRules("rotated" + suffix);
                            PortraitLayout.Current.Apply(tree, false);
                            await WaitFramesAsync(tree, 80);
                            await CheckRules("returned" + suffix);
                        }
                    }
                    await TapAsync(tree, CentreOf(confirm));
                    await WaitFramesAsync(tree, 45);

                    async Task CheckRules(string view)
                    {
                        string step = view + "-" + mode.ToLowerInvariant() + "-rules";
                        Rect2 safe = ScreenBounds(tree);
                        bool readable = safe.Encloses(CanvasRectOf(confirm)) && confirm.IsVisibleInTree() &&
                            (mode != "Dread" || rules.Count == 10 && rules.All(c => c.Modulate.A >= 0.99f &&
                                c.IsVisibleInTree() && c.GetParsedText().Length > 0 && c.GetContentHeight() <= c.Size.Y + 2 &&
                                safe.Encloses(CanvasRectOf(c))));
                        await TouchStepAsync(tree, step, $"pass={readable} rows={rules.Count} confirm={CanvasRect(confirm)} safe={safe}", results);
                        if (!readable) failures.Add(step);
                    }
                }
                else failures.Add(phase + "-" + mode + "-rules");
                var characters = screen.GetNode<Control>("CharSelectButtons/ButtonContainer");
                var first = characters.GetChildren().OfType<Control>().First(c => c.IsVisibleInTree());
                bool corners = CharacterChoicesClear(screen, characters);
                await TapAsync(tree, CentreOf(first));
                await WaitFramesAsync(tree, 55);
                Control help = screen.GetNode<Control>($"%{mode}InfoButton");
                Control? toggle = screen.GetNodeOrNull<Control>("RotatingTickbox");
                Control? scores = screen.GetNodeOrNull<Control>("ScoreContainer");
                Rect2[] scoreText = scores == null ? [] : Descendants(scores).OfType<Control>()
                    .Where(c => c is Label or RichTextLabel && c.IsVisibleInTree() && TextOf(c).Length > 0)
                    .Select(CanvasRectOf).ToArray();
                bool Reachable(Control control)
                {
                    Rect2 hit = TouchRectOf(control).Intersection(ScreenBounds(tree));
                    return Math.Min(hit.Size.X, hit.Size.Y) * ProofPointsPerUnit(tree.Root) >= 43.9f;
                }
                bool clear = corners && first.IsVisibleInTree() && CharacterChoicesClear(screen, characters) &&
                    help.IsVisibleInTree() && ScreenBounds(tree).Encloses(CanvasRectOf(help)) && Reachable(help) &&
                    (toggle == null || !toggle.IsVisibleInTree() || Reachable(toggle)) &&
                    scoreText.All(r => !r.Intersects(CanvasRectOf(first)) && ScreenBounds(tree).Encloses(r));
                if (mode == "Blitz" && !SafeAreaCanvas.IsPortrait && ScreenBounds(tree).Size.X < 1950f)
                {
                    Control label = screen.GetNode<Control>("BlitzPlaceholder");
                    Rect2 title = label.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, label.Size);
                    clear &= !title.Intersects(CanvasRectOf(screen.GetNode<Control>("InfoPanel"))) &&
                        !title.Intersects(CanvasRectOf(help));
                }
                Control start = screen.GetNode<Control>("ConfirmButton");
                if (!SafeAreaCanvas.IsPortrait && Prop(start, "IsEnabled") is true)
                    clear &= CanvasRectOf(start).End.X >= ScreenBounds(tree).End.X - 1f;
                await TouchStepAsync(tree, phase + "-" + mode.ToLowerInvariant(),
                    $"pass={clear} corners={corners} visible={first.IsVisibleInTree()} first={CanvasRect(first)} start={CanvasRect(start)} " +
                    $"help={TouchRectOf(help)} toggle={(toggle == null ? default : TouchRectOf(toggle))} scores={string.Join(", ", scoreText)} safe={ScreenBounds(tree)}", results);
                if (!clear) failures.Add(phase + "-" + mode);
                PopAll(stack);
                await WaitFramesAsync(tree, 30);
            }
        }
        await SetScreenFitFromMenuAsync(tree, game, 0);
        if (failures.Count > 0) throw new InvalidOperationException(string.Join(", ", failures));
    }

    private static bool CharacterChoicesClear(Control screen, Control row)
    {
        var characters = row.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
        return characters.Length > 0 && new[] { "BackButton", "ConfirmButton" }.All(name =>
            screen.GetNodeOrNull<Control>(name) is not { } corner || !corner.IsVisibleInTree() ||
            characters.All(c => !c.Intersects(TouchRectOf(corner))));
    }

    private static bool ModeCardsReadable(IReadOnlyList<Control> buttons, Control? back, LandscapeSafeBounds safe, out string detail)
    {
        Rect2 area = new Rect2(safe.Left, safe.Top, safe.Width, safe.Height).Grow(1f);
        bool clear = buttons.Count > 0 && back != null && back.IsVisibleInTree();
        foreach (Control button in buttons)
        {
            Rect2 card = CanvasRectOf(button);
            clear &= area.Encloses(card) && card.Size.X >= safe.TouchTarget - 1f && card.Size.Y >= safe.TouchTarget - 1f &&
                (back == null || !card.Intersects(CanvasRectOf(PhoneHitArea.Of(back) ?? back))) &&
                buttons.All(other => other == button || !card.Grow(-1f).Intersects(CanvasRectOf(other)));
        }
        detail = $"cards={buttons.Count} desktop={safe.IsDesktopSized} clear={clear}";
        return clear;
    }

    private static Rect2 DisplayBounds(SceneTree tree)
    {
        Rect2 display = DisplayServer.GetDisplaySafeArea();
        return tree.Root.GetVisibleRect().Intersection(tree.Root.GetFinalTransform().AffineInverse() * display);
    }

    private static Rect2 ScreenBounds(SceneTree tree)
    {
        if (SafeAreaCanvas.IsPortrait) return DisplayBounds(tree);
        var safe = LandscapeSafeArea.Measure(tree.Root);
        return new Rect2(safe.Left, safe.Top, safe.Width, safe.Height);
    }

    private static async Task CheckAscensionIntroAsync(SceneTree tree, Func<string, bool, string, Task> check)
    {
        const string type = "NAscensionSingleplayerFtue";
        if (FindScreen(tree, type) == null) ShowFtue(type);
        await WaitFramesAsync(tree, 100);
        var intro = FindScreen(tree, type) ?? throw new InvalidOperationException("Ascension tutorial missing.");
        var text = intro.GetNode<RichTextLabel>("VerticalPopup/VBoxContainer/Disclaimer");
        var button = intro.GetNode<Control>("FtueConfirmButton");
        Rect2 safe = ScreenBounds(tree);
        bool clear = text.GetParsedText().Length > 0 && text.GetContentHeight() <= text.Size.Y + 2 &&
            safe.Encloses(CanvasRectOf(button)) && safe.Encloses(CanvasRectOf(text)) &&
            !CanvasRectOf(button).Intersects(CanvasRectOf(text));
        await check("ascension-intro", clear, $"note={CanvasRect(text)} confirm={CanvasRect(button)}");
        await TapFtueConfirmAsync(tree);
        if (FindScreen(tree, type) != null) throw new InvalidOperationException("Ascension tutorial remained open.");
    }

    private static bool ReadableTextFits(RichTextLabel label)
    {
        float points = label.GetThemeFontSize("normal_font_size") * Math.Abs(label.GetGlobalTransformWithCanvas().Scale.Y) *
            ProofPointsPerUnit(label.GetWindow());
        return label.IsVisibleInTree() && points >= 11f && label.GetParsedText().Length > 0 &&
            label.GetContentWidth() <= label.Size.X + 2f && label.GetContentHeight() <= label.Size.Y + 2f;
    }

    private static async Task CheckAscensionOptionsAsync(SceneTree tree, Control screen, string mode)
    {
        if (screen.GetNodeOrNull<Control>("%AscensionPanel") is not { } panel || !panel.IsVisibleInTree()) return;
        var row = panel.GetNode<Control>("HBoxContainer");
        var label = row.GetNode<RichTextLabel>("AscensionDescription/Description");
        var left = row.GetNode<Control>("LeftArrowContainer/LeftArrow");
        var right = row.GetNode<Control>("RightArrowContainer/RightArrow");
        var start = TouchRectOf(screen.GetNode<Control>("ConfirmButton"));
        var back = TouchRectOf(screen.GetNode<Control>("BackButton"));
        int Level() => (int)Prop(panel, "Ascension")!;
        int original = Level();
        var visited = new HashSet<int>();
        void Measure()
        {
            visited.Add(Level());
            if (!ReadableTextFits(label) || !ScreenBounds(tree).Encloses(CanvasRectOf(label)))
                throw new InvalidOperationException($"{mode} level {Level()} rules {label.GetContentWidth()}x{label.GetContentHeight()} in {label.Size}.");
            foreach (var arrow in new[] { left, right })
            {
                if (!arrow.IsVisibleInTree()) continue;
                var hit = TouchRectOf(arrow).Intersection(ScreenBounds(tree));
                if (Math.Min(hit.Size.X, hit.Size.Y) * ProofPointsPerUnit(tree.Root) < 43.9f || hit.Intersects(start) || hit.Intersects(back))
                    throw new InvalidOperationException($"{mode} level {Level()} {arrow.Name} hit={hit} back={back} start={start}");
            }
        }
        Measure();
        foreach (var arrow in new[] { left, right, left })
        {
            while (arrow.IsVisibleInTree())
            {
                if (arrow == left && visited.Contains(0) && Level() == original) break;
                int expected = Level() + (arrow == left ? -1 : 1);
                Vector2 tap = CentreOf(arrow);
                if (arrow == left && !SafeAreaCanvas.IsPortrait && screen.GetType().FullName == PortraitSubmenuLayout.CustomRunTypeName)
                    tap.Y -= CanvasRectOf(arrow).Size.Y * 0.25f;
                await TapAsync(tree, tap);
                await WaitFramesAsync(tree, 10);
                if (Level() != expected) throw new InvalidOperationException($"{mode} expected Ascension {expected}, got {Level()}.");
                if ((Level() is 0 or 6 || !SafeAreaCanvas.IsPortrait && Level() == 7) && !visited.Contains(Level()))
                    await AuditStepAsync(tree, mode + "-ascension-" + Level(), null);
                Measure();
            }
        }
        if (Level() != original || visited.Count < 2) throw new InvalidOperationException($"{mode} did not cycle the Ascension arrows.");
        GD.Print($"Portrait proof Ascension: {mode} levels={visited.Count} restored={Level()}");
    }

    private static void CheckLandscapeCustom(SceneTree tree, Control screen, string step)
    {
        float points = ProofPointsPerUnit(tree.Root);
        Rect2 safe = ScreenBounds(tree).Grow(1f);
        var input = screen.GetNode<LineEdit>("%SeedInput");
        Rect2 seed = CanvasRectOf(input);
        if (screen.GetNodeOrNull<Control>("LeftContainer/GameModeDropdown") is { } dropdown &&
            Math.Abs(CanvasRectOf(dropdown).GetCenter().Y - seed.GetCenter().Y) > 1f)
            throw new InvalidOperationException($"{step} dropdown={CanvasRect(dropdown)} seed={seed}.");
        Rect2 start = TouchRectOf(screen.GetNode<Control>("ConfirmButton"));
        Rect2 back = TouchRectOf(screen.GetNode<Control>("BackButton"));
        Rect2 track = CanvasRectOf(screen.GetNode<Control>("RightContainer/ModifiersList/ScrollContainer/Scrollbar"));
        var warning = screen.GetNode<Label>("Disclaimer");
        int font = warning.GetThemeFontSize("font_size");
        var text = warning.GetThemeFont("font").GetStringSize(warning.Text, fontSize: font);
        var choices = screen.GetNode("LeftContainer/CharSelectButtons/ButtonContainer").GetChildren().OfType<Control>()
            .Where(c => c.GetType().Name == "NCharacterSelectButton" && c.IsVisibleInTree()).Select(TouchRectOf).ToArray();
        if (!safe.Encloses(track) || track.Intersects(start) || !safe.Encloses(seed) || seed.Size.Y * points < 43.9f ||
            input.GetThemeFontSize("font_size") * points < 11f || font * points < 11f || text.X > warning.Size.X + 1f ||
            !safe.Encloses(LabelLine(warning)) || !Separate(choices) || choices.Length < 5 ||
            choices.Any(c => c.Intersects(back) || !safe.Encloses(c) || c.Size.X * points < 43.9f))
            throw new InvalidOperationException($"{step} seed={seed} warning={LabelLine(warning)} text={text} scrollbar={track} confirm={start} back={back} characters={string.Join(", ", choices)}");
    }

    private static async Task CheckCustomControlsAsync(SceneTree tree, Control screen, string step)
    {
        var characters = Descendants(screen).OfType<Control>().Where(c => c.GetType().Name == "NCharacterSelectButton" &&
            c.IsVisibleInTree() && Prop(c, "IsLocked") is false).ToList();
        var selected = characters.Single(c => Prop(c, "IsSelected") is true);
        var other = characters.First(c => c != selected);
        foreach (var button in new[] { other, selected })
        {
            await TapAsync(tree, CentreOf(button));
            await WaitFramesAsync(tree, 20);
            if (Prop(button, "IsSelected") is not true || characters.Count(c => Prop(c, "IsSelected") is true) != 1)
                throw new InvalidOperationException("A Custom character did not respond to a tap.");
        }
        var list = screen.GetNode<Control>("RightContainer/ModifiersList/ScrollContainer");
        var modifiers = list.GetNode("Mask/Content").GetChildren().OfType<Control>()
            .Where(c => c.GetType().Name == "NRunModifierTickbox" && c.IsVisibleInTree()).ToArray();
        async Task Toggle(Control modifier)
        {
            Rect2 view = CanvasRectOf(list.GetNode<Control>("Mask")).Intersection(ScreenBounds(tree));
            Rect2 hit = TouchRectOf(modifier).Intersection(view);
            if (SafeAreaCanvas.IsPortrait && hit.Size.Y * ProofPointsPerUnit(tree.Root) < 43.9f)
                throw new InvalidOperationException($"Custom modifier {CanvasRectOf(modifier)} clipped by {view}.");
            bool ticked = Prop(modifier, "IsTicked") is true;
            foreach (bool expected in new[] { !ticked, ticked })
            {
                await TapAsync(tree, hit.GetCenter());
                await WaitFramesAsync(tree, 12);
                if (Prop(modifier, "IsTicked") is not bool actual || actual != expected)
                    throw new InvalidOperationException("A Custom modifier did not respond to a tap.");
            }
        }
        await Toggle(modifiers[0]);
        if (SafeAreaCanvas.IsPortrait)
        {
            Rect2 track = CanvasRectOf(list.GetNode<Control>("Scrollbar"));
            Vector2 from = new(track.GetCenter().X, track.Position.Y + track.Size.Y * 0.01f);
            await DragAsync(tree, from, from + new Vector2(0f, track.Size.Y), 14);
            await WaitFramesAsync(tree, 50);
            await Toggle(modifiers[^1]);
            await AuditStepAsync(tree, step + "-last-modifier", null);
        }
        if (Sts2.GetType(ScreensNs + "Blitz.NBlitzScreen") != null)
            await CheckCustomDropdownAsync(tree, screen, step + "-dropdown");
    }

    private static async Task CheckCustomDropdownAsync(SceneTree tree, Control screen, string step)
    {
        var dropdown = screen.GetNode<Control>("LeftContainer/GameModeDropdown");
        var options = dropdown.GetNode<Control>("%DropdownContainer");
        float points = ProofPointsPerUnit(tree.Root);
        var caption = dropdown.GetNode<Label>("Container/CurrentOption/Label");
        if (caption.GetThemeFontSize("font_size") * caption.GetGlobalTransformWithCanvas().Y.Length() * points < 11f)
            throw new InvalidOperationException($"{step} selected mode text is too small.");
        string Selected() => Prop(dropdown, "SelectedGameMode")!.ToString()!;
        string original = Selected();
        string[] modes = ["Standard", "Blitz", "Dread"];
        string[] visits = modes.Where(m => m != original).Append(original).Append("").ToArray();
        foreach (string mode in visits)
        {
            await TapAsync(tree, CentreOf(dropdown));
            await WaitFramesAsync(tree, 24);
            var items = options.GetNode("VBoxContainer").GetChildren().OfType<Control>()
                .Where(c => c.IsVisibleInTree() && c.GetType().Name == "NCustomGameModeDropdownItem").ToArray();
            Rect2 panel = CanvasRectOf(options);
            if (mode == visits[0]) await AuditStepAsync(tree, step, null);
            if (!options.IsVisibleInTree() || items.Length != modes.Length || !ScreenBounds(tree).Grow(1f).Encloses(panel) ||
                panel.Intersects(TouchRectOf(screen.GetNode<Control>("BackButton"))) ||
                !Separate(items.Select(CanvasRectOf).ToArray()) || items.Any(item =>
                    CanvasRectOf(item).Size.Y * points < 43.9f || !panel.Grow(1f).Encloses(CanvasRectOf(item)) ||
                    item.GetNode<Label>("Label").GetThemeFontSize("font_size") *
                        item.GetGlobalTransformWithCanvas().Y.Length() * points < 11f))
                throw new InvalidOperationException($"{step} items={items.Length} panel={panel} rows={string.Join(", ", items.Select(c => CanvasRect(c)))} pointer={tree.Root.GuiGetHoveredControl()?.GetPath()}");
            if (mode.Length == 0)
                await TapAsync(tree, CentreOf(screen.GetNode<Control>("LeftContainer/CustomModeTitle")));
            else
            {
                var item = items.Single(c => Prop(c, "GameMode")!.ToString() == mode);
                var box = CanvasRectOf(item);
                await TapAsync(tree, item == items[0] ? new Vector2(box.GetCenter().X, box.Position.Y + 8f) : box.GetCenter());
            }
            await WaitFramesAsync(tree, 35);
            if (options.IsVisibleInTree() || Selected() != (mode.Length == 0 ? original : mode))
                throw new InvalidOperationException($"{step} selected {Selected()} after tapping '{mode}', open={options.IsVisibleInTree()}.");
        }
    }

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
            if (name == "StandardButton") await CheckAscensionIntroAsync(tree, Check);
            var intro = FindScreen(tree, "NBlitzInfoDisclaimer") ?? FindScreen(tree, "NDreadInfoDisclaimer");
            if (intro?.GetNodeOrNull<Control>("Image/ConfirmButton") is { } acknowledge)
            {
                await TapAsync(tree, VisibleCentreOf(acknowledge, canvas));
                await WaitFramesAsync(tree, 50);
            }
            bool visible = true;
            string detail = type;
            float points = ProofPointsPerUnit(tree.Root);
            if (name == "StandardButton")
            {
                var info = dest.GetNode<Control>("InfoPanel/VBoxContainer");
                float rules = new[] { "DescriptionLabel", "Relic/Description" }
                    .Select(path => info.GetNode<RichTextLabel>(path))
                    .Min(l => l.GetThemeFontSize("normal_font_size") * l.GetGlobalTransformWithCanvas().Scale.Y * points);
                Rect2 start = TouchRectOf(dest.GetNode<Control>("ConfirmButton")).Intersection(tree.Root.GetVisibleRect());
                bool clear = Descendants(dest.GetNode<Control>("%AscensionPanel")).OfType<Control>()
                    .Where(c => c.GetType().Name == "NGoldArrowButton" && c.IsVisibleInTree())
                    .Select(TouchRectOf).All(r => Math.Min(r.Size.X, r.Size.Y) * points >= 43.9f && !r.Intersects(start));
                visible &= clear && rules >= 11f && start.Size.Y * points >= 43.9f;
                detail += $" rules={rules:F1}pt start={start} arrowsClear={clear}";
            }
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
                var board = dest.GetNode<Control>("Leaderboards");
                float boardTop = CanvasRectOf(board).Position.Y;
                var title = Descendants(board).OfType<Label>().First(c => c.Name == "Title" && c.IsVisibleInTree());
                float titlePt = title.GetThemeFontSize("font_size") * title.GetGlobalTransformWithCanvas().Scale.Y * points;
                visible = first.IsVisibleInTree() && firstText.GetParsedText().Length > 0 && firstTop > headingBottom && lastBottom < boardTop &&
                    titlePt >= 11f && ScreenBounds(tree).Encloses(CanvasRectOf(title));
                detail += $" headingBottom={headingBottom:F0} firstModifier={firstTop:F0} lastBottom={lastBottom:F0} boardTop={boardTop:F0} title={titlePt:F1}pt";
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
                var rows = dest.GetNode<Control>("RightContainer/ModifiersList/ScrollContainer/Mask/Content");
                float shortest = rows.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree() && c.GetType().Name == "NRunModifierTickbox")
                    .Select(c => TouchRectOf(c).Size.Y * points).DefaultIfEmpty(0f).Min();
                var randomizeButton = dest.GetNode<Control>("RightContainer/HBoxContainer/CustomRunRandomizeButton");
                Rect2 randomize = TouchRectOf(randomizeButton);
                var characters = Descendants(dest).OfType<Control>()
                    .Where(c => c.IsVisibleInTree() && c.GetType().Name == "NCharacterSelectButton").Select(TouchRectOf).ToArray();
                visible &= ReadableTextFits(randomizeButton.GetNode<RichTextLabel>("Label")) && characters.Length >= 5 &&
                    Separate(characters) && characters.All(r => Math.Min(r.Size.X, r.Size.Y) * points >= 43.9f && ScreenBounds(tree).Encloses(r));
                float listTop = CanvasRectOf(dest.GetNode<Control>("RightContainer/ModifiersList")).Position.Y;
                visible &= shortest >= 43.9f && randomize.Size.Y * points >= 43.9f && randomize.End.Y < listTop;
                visible &= seed.IsVisibleInTree() && tree.Root.GetVisibleRect().Encloses(seedRow) && seedRow.End.Y < modifiers.Position.Y;
                detail += $" seedBottom={seedRow.End.Y:F0} modifiersTop={modifiers.Position.Y:F0} row={shortest:F1}pt randomize={randomize}";
            }
            string step = "mode-" + name.Replace("Button", "", StringComparison.Ordinal).Replace("Run", "", StringComparison.Ordinal).ToLowerInvariant();
            await Check(step, visible, detail);
            if (name is "StandardButton" or "BlitzButton" or "CustomRunButton") await CheckAscensionOptionsAsync(tree, dest, step);
            if (name == "CustomRunButton") await CheckCustomControlsAsync(tree, dest, step);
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
