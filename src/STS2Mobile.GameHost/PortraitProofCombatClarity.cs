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
    private static Rect2 LabelLine(Label label, bool toBaseline = false)
    {
        int fontSize = label.GetThemeFontSize("font_size");
        Font font = label.GetThemeFont("font");
        Vector2 text = font.GetStringSize(label.Text, fontSize: fontSize);
        float y = label.VerticalAlignment switch
        {
            VerticalAlignment.Center => (label.Size.Y - text.Y) * 0.5f,
            VerticalAlignment.Bottom => label.Size.Y - text.Y,
            _ => 0f,
        };
        return label.GetGlobalTransformWithCanvas() * new Rect2(0f, y, label.Size.X, toBaseline ? font.GetAscent(fontSize) : text.Y);
    }

    private static async Task CheckCombatRulesAsync(SceneTree tree, string prefix, Func<string, bool, string, Task> check)
    {
        const string type = "NCombatRulesFtue";
        ShowFtue(type);
        await WaitFramesAsync(tree, 1);
        var tutorial = FindScreen(tree, type) ?? throw new InvalidOperationException("Combat tutorial missing.");
        var image = tutorial.GetNode<Control>("Image");
        var text = tutorial.GetNode<RichTextLabel>("Description");
        var title = tutorial.GetNode<Label>("Header");
        var count = tutorial.GetNode<Label>("PageCount");
        var back = tutorial.GetNode<Control>("LeftArrow");
        var next = tutorial.GetNode<Control>("RightArrow");
        if (!next.Visible) Call(tutorial, "Start");
        var pages = new Dictionary<int, (string Count, string Text, float Width)>();
        int[] path = prefix == "land" ? [1, 2, 3] : [1, 2, 1, 2, 3];
        for (int i = 0; i < path.Length; i++)
        {
            await WaitFramesAsync(tree, 70);
            int page = path[i];
            Rect2 safe = ScreenBounds(tree).Grow(1f);
            Rect2 art = CanvasRectOf(image);
            Rect2 body = CanvasRectOf(text);
            string rules = text.GetParsedText();
            bool correct = pages.TryGetValue(page, out var expected)
                ? count.Text == expected.Count && rules == expected.Text && Math.Abs(body.Size.X - expected.Width) < 1f
                : pages.Values.All(other => count.Text != other.Count && rules != other.Text);
            pages[page] = (count.Text, rules, body.Size.X);
            Rect2 heading = LabelLine(title);
            Rect2 counter = LabelLine(count);
            bool CaptionsFit(Label label) => label.Text.Length > 0 &&
                label.GetThemeFontSize("font_size") * label.GetGlobalTransformWithCanvas().Y.Length() * ProofPointsPerUnit(tree.Root) >= 11f &&
                label.GetMinimumSize().X <= label.Size.X + 1f && label.GetMinimumSize().Y <= label.Size.Y + 1f;
            bool Clear(Control arrow)
            {
                Rect2 hit = TouchRectOf(arrow);
                return safe.Encloses(hit) && !hit.Intersects(art) && !hit.Intersects(body) &&
                    !hit.Intersects(counter) && !hit.Intersects(heading) && hit.Size.X >= PortraitBands.MinTarget && hit.Size.Y >= PortraitBands.MinTarget;
            }
            bool passed = correct && CaptionsFit(title) && CaptionsFit(count) && ReadableTextFits(text) &&
                safe.Encloses(heading) && safe.Encloses(counter) && heading.End.Y <= counter.Position.Y + 1f &&
                Math.Max(body.End.Y, art.End.Y) <= heading.Position.Y && safe.Encloses(art) && safe.Encloses(body) &&
                !art.Intersects(body) && back.Visible == (page > 1) && (!back.Visible || Clear(back)) && next.Visible && Clear(next);
            await check($"{prefix}-rules-{i + 1}", passed,
                $"page={page} correct={correct} art={CanvasRect(image)} body={CanvasRect(text)} title={heading} count={counter} back={CanvasRect(back)} next={CanvasRect(next)}");
            await TapAsync(tree, CentreOf(i + 1 < path.Length && path[i + 1] < page ? back : next));
        }
        await WaitFramesAsync(tree, 135);
        if (FindScreen(tree, type) != null) throw new InvalidOperationException("Combat tutorial remained open.");
    }

    private static bool PortraitHandClear(SceneTree tree, out string detail)
    {
        var cards = HandHolders(tree).Select(h => CanvasRectOf(h.GetNodeOrNull<Control>("%Hitbox") ?? h)).ToList();
        var visible = Descendants(tree.Root).OfType<Control>().Where(c => c.IsVisibleInTree()).ToList();
        var end = visible.FirstOrDefault(c => c.GetType().Name == "NEndTurnButton");
        var energy = visible.FirstOrDefault(c => c.GetType().Name == "NEnergyCounter");
        var bars = visible.Where(c => c.GetType().Name == "NHealthBar")
            .Select(c => CanvasRectOf(c.GetNode<Control>("%HpBarContainer"))).ToList();
        var area = tree.Root.GetVisibleRect();
        bool ping = visible.Any(c => c.Name == "PingButton" && area.Intersects(TouchRectOf(c)));
        Rect2 button = end == null ? default : TouchRectOf(end);
        Rect2 counter = energy == null ? default : CanvasRectOf(energy);
        var collisions = cards.Where(r => r.Intersects(button) || r.Intersects(counter) || bars.Any(b => b.Intersects(r))).ToList();
        detail = $"cards={cards.Count} end={button} energy={counter} bars={bars.Count} ping={ping} overlaps={string.Join(",", collisions)}";
        return cards.Count > 0 && bars.Count > 0 && !ping && collisions.Count == 0 &&
            button.HasArea() && area.Encloses(button) && counter.HasArea() && area.Encloses(counter);
    }

    private static async Task RunPortraitCombatClarityAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0,
            fivePotions: false, thirtyRelics: false, pageTwo: false, addThreePotions: true, closeRelicHover: true);
        await WaitFramesAsync(tree, 60);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        var results = new List<string>();
        var failures = new List<string>();

        async Task Check(string step, bool passed, string details)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"passed={passed} {details}", results);
        }

        List<Rect2> VisibleIntents() => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == "NIntent" && c.IsVisibleInTree())
            .Select(CanvasRectOf).Where(r => r.HasArea()).ToList();

        Rect2 CardRect(Control holder) => CanvasRectOf(holder.GetNodeOrNull<Control>("%Hitbox") ?? holder);

        float RulesPoints(Control holder)
        {
            var rules = ((Control)Prop(holder, "CardNode")!).GetNode<RichTextLabel>("%DescriptionLabel");
            float points = (float)SafeAreaCanvas.ShortEdgePoints();
            return rules.GetThemeFontSize("normal_font_size") * Math.Abs(rules.GetGlobalTransformWithCanvas().Scale.Y) *
                (points > 0 ? points : LandscapeLayoutMath.PhoneBaselineShortEdgePoints) / tree.Root.GetVisibleRect().Size.X;
        }

        List<(Control Enemy, float CenterX, int Z, int Badge, int DisplayZ, bool DisplayRel, int IntentZ, bool IntentRel)> InspectEnemies()
        {
            var list = new List<(Control, float, int, int, int, bool, int, bool)>();
            foreach (Control enemy in GetLivingEnemyNodes(tree))
            {
                Control? hitbox = enemy.GetNodeOrNull<Control>("%Hitbox") ?? enemy.GetNodeOrNull<Control>("Hitbox");
                Rect2 rect = hitbox != null ? CanvasRectOf(hitbox) : CanvasRectOf(enemy);
                float cx = rect.Position.X + rect.Size.X * 0.5f;
                Control? display = enemy.GetNodeOrNull<Control>("%HealthBar") ?? enemy.GetNodeOrNull<Control>("HealthBar");
                Control? intents = enemy.GetNodeOrNull<Control>("%Intents") ?? enemy.GetNodeOrNull<Control>("Intents");
                Label? badgeLabel = display?.GetNodeOrNull<Label>("PortraitOrderBadge/Numeral");
                int badge = badgeLabel != null && badgeLabel.IsVisibleInTree() && int.TryParse(badgeLabel.Text, out int n) ? n : 0;
                list.Add((enemy, cx, enemy.ZIndex, badge,
                    display?.ZIndex ?? -1, display?.ZAsRelative ?? true,
                    intents?.ZIndex ?? -1, intents?.ZAsRelative ?? true));
            }
            list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            return list;
        }

        bool AreBadgesMonotonic(
            List<(Control Enemy, float CenterX, int Z, int Badge, int DisplayZ, bool DisplayRel, int IntentZ, bool IntentRel)> rows,
            int[] expectedBadges)
        {
            if (rows.Count != expectedBadges.Length) return false;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Badge != expectedBadges[i]) return false;
                if (rows[i].DisplayZ != 2 || !rows[i].DisplayRel) return false;
                if (rows[i].IntentZ != 2 || !rows[i].IntentRel) return false;
                if (i > 0 && rows[i].CenterX <= rows[i - 1].CenterX + 20f) return false;
            }
            return true;
        }

        string FormatRows(
            List<(Control Enemy, float CenterX, int Z, int Badge, int DisplayZ, bool DisplayRel, int IntentZ, bool IntentRel)> rows) =>
            string.Join(",", rows.Select(r => $"#{r.Badge}@{r.CenterX:F0}(z={r.Z},dz={r.DisplayZ}/{(r.DisplayRel ? "r" : "a")},iz={r.IntentZ}/{(r.IntentRel ? "r" : "a")})"));

        int VisibleHandIndices() => HandHolders(tree)
            .Select(h => h.GetNodeOrNull<Label>("%HandIndex") ?? h.GetNodeOrNull<Label>("HandIndex"))
            .Count(l => l != null && l.IsVisibleInTree());

        async Task WinAndClearAsync()
        {
            await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
            await WaitFramesAsync(tree, 90);
            Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
            await WaitFramesAsync(tree, 25);
        }

        // 1. Two-enemy fight: strict left-to-right, no order badges, HandIndex hidden, raised cards readable in 5-card and 8-card hands.
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 3m);
        await WaitFramesAsync(tree, 60);

        await CheckCombatRulesAsync(tree, "portrait", Check);
        var twoRows = InspectEnemies();
        int handIdxCount = VisibleHandIndices();
        bool twoOk = twoRows.Count == 2 &&
            twoRows[0].CenterX < twoRows[1].CenterX &&
            twoRows[0].Z == 1 && twoRows[1].Z == 0 &&
            twoRows.All(r => r.Badge == 0 && r.DisplayZ == 2 && r.DisplayRel && r.IntentZ == 2 && r.IntentRel) &&
            handIdxCount == 0;
        await Check("portrait-2-enemies", twoOk, $"enemies=[{FormatRows(twoRows)}] handIndexVisible={handIdxCount}");

        // Tap-raised 5-card and 8-card portrait hand cards.
        string[][] hands =
        [
            ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"],
            ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "CORRUPTION", "STRIKE_IRONCLAD"],
        ];
        Vector2 dismissSpot = new(540f, 360f);
        foreach (string[] cards in hands)
        {
            await TrimHandToAsync(Sts2, player, cards);
            await SetPlayerEnergyAsync(Sts2, player, 3m);
            await WaitFramesAsync(tree, 50);

            List<Control> holders = HandHolders(tree);
            await Check($"portrait-hand-{holders.Count}", PortraitHandClear(tree, out string hand), hand);
            int energy = EnergyOf(player);
            int bashIdx = holders.FindIndex(h => CardName(h) == "Bash");
            Control bash = holders[bashIdx];
            var rules = ((Control)Prop(bash, "CardNode")!).GetNode<RichTextLabel>("%DescriptionLabel");
            int originalFont = rules.GetThemeFontSize("normal_font_size");
            await TapAsync(tree, PointOnCard(bash, 0.25f, 0.35f));
            await WaitFramesAsync(tree, 35);

            Rect2 bashRect = CardRect(bash);
            List<Rect2> intents = VisibleIntents();
            int covered = intents.Count(i => bashRect.Intersects(i));
            int coveredBars = CoveredHealthBars(tree, bashRect);
            var tips = await DrawnTipsFor(tree, bash);
            bool tipsClear = CombatTipsClear(tree, tips, out string detail) && tips.All(t => !t.Intersects(bashRect));
            float pts = RulesPoints(bash);
            float minPts = holders.Count <= 5 ? 11.0f : 10.5f;
            bool fits = rules.GetContentHeight() <= rules.Size.Y + 1f && rules.GetContentWidth() <= rules.Size.X + 1f;
            bool raisedOk = PhoneTouchCards.RaisedHolder == bash && fits && MathF.Round(pts, 3) >= minPts && intents.Count > 0 && covered == 0 &&
                coveredBars == 0 && tipsClear && EnergyOf(player) == energy;
            await Check($"portrait-read-{holders.Count}", raisedOk,
                $"card={CardName(bash)} rules={pts:F3}pt fits={fits} font={rules.GetThemeFontSize("normal_font_size")} rect=[{bashRect.Position.X:F0},{bashRect.Position.Y:F0} {bashRect.Size.X:F0}x{bashRect.Size.Y:F0}] intents={intents.Count} covered={covered} covered-bars={coveredBars} energy={EnergyOf(player)} {detail}");

            // Switch to neighbour card directly, then dismiss with an outside tap.
            Control neighbour = holders[bashIdx + 1];
            await TapAsync(tree, PointOnCard(neighbour, 0.25f, 0.35f));
            await WaitFramesAsync(tree, 30);
            bool switched = PhoneTouchCards.RaisedHolder == neighbour && EnergyOf(player) == energy &&
                rules.GetThemeFontSize("normal_font_size") == originalFont;
            await TapAsync(tree, dismissSpot);
            await WaitFramesAsync(tree, 30);
            bool dismissed = PhoneTouchCards.RaisedHolder == null && EnergyOf(player) == energy;
            if (!switched || !dismissed)
                failures.Add($"portrait-read-switch-{holders.Count}");
            results.Add($"portrait-read-switch-{holders.Count} switched={switched} dismissed={dismissed}");
        }

        await WinAndClearAsync();

        // 2. Three-enemy fight (The Kin): left-to-right F/B/F stagger, badges 1,2,3, combat tooltip clear of intents.
        await EnterEncounterAsync(Sts2, tree, player, "THE_KIN_BOSS", 42UL);
        await WaitFramesAsync(tree, 100);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);

        int beltSize = (int)Prop(player, "MaxPotionCount")!;
        int VisibleSlots() => Descendants(FindScreen(tree, "NTopBar")!).OfType<Control>()
            .Count(c => c.GetType().Name == "NPotionHolder" && c.IsVisibleInTree());

        async Task CheckKin(string step, int handSize, bool extraSlot = false)
        {
            var rows = InspectEnemies();
            bool ordered = AreBadgesMonotonic(rows, [1, 2, 3]) && rows[0].Z == 1 && rows[1].Z == 0 && rows[2].Z == 1;
            var bars = rows.Select(r => BarAndBadge(r.Enemy)).ToArray();
            Rect2 bar = bars[1];
            var attacks = IntentReadouts(tree).Select(a => CanvasRectOf(a.Label)).ToArray();
            var icons = VisibleIntents();
            var items = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToList();
            int visible = items.Count(c => c.GetType().Name == "NRelicInventoryHolder" &&
                Descendants(c).OfType<CanvasItem>().Any(i => i.Name == "Icon" && i.IsVisibleInTree() && i.Modulate.A > 0.9f));
            var relics = items.Select(CanvasRectOf).ToArray();
            var powers = rows.SelectMany(r => Descendants(r.Enemy)).OfType<Control>()
                .Where(c => c.GetType().Name == "NPower" && c.IsVisibleInTree()).Select(CanvasRectOf).ToArray();
            var badges = rows.Select(r => CanvasRectOf(r.Enemy.GetNode<Control>("%HealthBar/PortraitOrderBadge"))).ToArray();
            var cards = HandHolders(tree).Select(CardRect).ToArray();
            bool clear = Separate(bars) && attacks.Length > 0 && attacks.All(a => !a.Intersects(bar.Grow(6f))) &&
                icons.Count > 0 && icons.All(i => !i.Intersects(bar) && !relics.Any(r => i.Intersects(r))) &&
                powers.Length > 0 && powers.All(p => p.HasArea() && !badges.Any(b => p.Intersects(b)) && !cards.Any(c => p.Intersects(c)));
            bool handClear = PortraitHandClear(tree, out string hand);
            int slots = VisibleSlots();
            var labels = Descendants(tree.Root).OfType<Label>().Where(l => l.IsVisibleInTree() &&
                (l.Name == "DebugSeed" || l.Name == "ReleaseInfo")).ToArray();
            var pause = FindScreen(tree, "NTopBar")!.GetNode<Control>("%PauseButton");
            bool labelsClear = labels.All(l => tree.Root.GetVisibleRect().Encloses(CanvasRectOf(l)) &&
                CanvasRectOf(l).End.Y <= CanvasRectOf(pause).Position.Y + 20f);
            await Check(step, ordered && clear && handClear && cards.Length == handSize && visible == Math.Min(20, RelicCount(player)) &&
                labelsClear && slots == (extraSlot ? 4 : beltSize),
                $"enemies=[{FormatRows(rows)}] slots={slots} rear={bar} attacks={string.Join(",", attacks)} icons={string.Join(",", icons)} " +
                $"pause={CanvasRect(pause)} labels={string.Join(",", labels.Select(l => $"{l.Name}{CanvasRect(l)}"))} " +
                $"powers={string.Join(",", powers)} badges={string.Join(",", badges)} relics={visible} {hand}");
        }
        await CheckKin("portrait-3-the-kin", 5);

        // Tap the middle enemy to inspect its combat tooltip and verify no enemy intent is covered.
        await TapAsync(tree, EnemyCentre(InspectEnemies()[1].Enemy));
        await WaitFramesAsync(tree, 35);
        List<Control> visibleTips = Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == "NHoverTipSet" && c.IsVisibleInTree()).ToList();
        List<Rect2> kinIntents = VisibleIntents();
        int tipCoveredIntents = 0;
        var tipRects = new List<Rect2>();
        foreach (Control tip in visibleTips)
        {
            foreach (Node child in tip.GetChildren())
            {
                if (child is Control col && col.IsVisibleInTree() && col.GetChildCount() > 0)
                {
                    Rect2 tr = CanvasRectOf(col);
                    if (!tr.HasArea()) continue;
                    tipRects.Add(tr);
                    tipCoveredIntents += kinIntents.Count(i => tr.Intersects(i));
                }
            }
        }
        bool readoutsClear = CombatTipsClear(tree, tipRects, out string tipDetail);
        bool tipOk = readoutsClear && kinIntents.Count > 0 && tipCoveredIntents == 0;
        await Check("portrait-3-tooltip", tipOk,
            $"tips={tipRects.Count} intents={kinIntents.Count} coveredIntents={tipCoveredIntents} {tipDetail}");

        await TapAsync(tree, dismissSpot);
        await WaitFramesAsync(tree, 20);
        await TrimHandToAsync(Sts2, player, hands[1]);
        await WaitFramesAsync(tree, 60);
        await CheckKin("portrait-3-eight-cards", 8);
        await FillRelicInventoryAsync(tree, player, 10);
        await CheckKin("portrait-3-one-relic-row", 8);
        await FillRelicInventoryAsync(tree, player, 30);
        await CheckKin("portrait-3-full-inventory", 8);
        Call(player, "AddToMaxPotionCount", 4 - beltSize);
        await WaitFramesAsync(tree, 60);
        await CheckKin("portrait-3-four-slots", 8, extraSlot: true);
        await WinAndClearAsync();

        // 3. Four- and five-enemy encounters, mid-fight death badge pinning, mid-fight summon slot reuse, and landscape cleanup.
        await EnterEncounterAsync(Sts2, tree, player, "TWO_TAILED_RATS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 80);

        async Task CheckCrowdedHand(int count, int handSize, int expectedSlots = 4)
        {
            var rows = InspectEnemies();
            bool ordered = AreBadgesMonotonic(rows, Enumerable.Range(1, count).ToArray()) &&
                rows.Select(r => r.Z).SequenceEqual(Enumerable.Range(0, count).Select(i => 1 - i % 2));
            var bars = rows.Select(r => BarAndBadge(r.Enemy)).ToArray();
            var relics = FindScreen(tree, "NRelicInventory")!.GetChildren().OfType<Control>()
                .Where(r => r.IsVisibleInTree()).Select(CanvasRectOf).ToArray();
            var icons = VisibleIntents();
            var attacks = IntentReadouts(tree).Select(a => CanvasRectOf(a.Label)).ToArray();
            bool clear = icons.Concat(attacks).All(i => !bars.Any(b => i.Intersects(b)) && !relics.Any(r => i.Intersects(r)));
            bool handClear = PortraitHandClear(tree, out string hand);
            bool staggered = rows.Where(r => r.Z == 0).Max(r => r.Enemy.Position.Y) < rows.Where(r => r.Z == 1).Min(r => r.Enemy.Position.Y);
            string step = expectedSlots == 10 ? $"portrait-{count}-long-belt" : handSize == 5 ? $"portrait-{count}-enemies" : $"portrait-{count}-eight-cards";
            int slots = VisibleSlots();
            await Check(step, slots == expectedSlots && ordered && staggered && handClear && HandHolders(tree).Count == handSize &&
                Separate(icons) && Separate(bars) && clear &&
                bars.Length == count && icons.Count == count && attacks.Length > 0 && RelicCount(player) == 30,
                $"enemies=[{FormatRows(rows)}] slots={slots} staggered={staggered} bars={string.Join(",", bars)} icons={string.Join(",", icons)} attacks={string.Join(",", attacks)} {hand}");
        }

        foreach (int count in new[] { 4, 5 })
        {
            await AddRatsToCountAsync(tree, count);
            await TrimHandToAsync(Sts2, player, hands[0]);
            await WaitFramesAsync(tree, 60);
            await CheckCrowdedHand(count, hands[0].Length);

            Control rear = InspectEnemies()[1].Enemy;
            float start = rear.Position.Y, min = start, max = start;
            void SampleRear()
            {
                min = Math.Min(min, rear.Position.Y);
                max = Math.Max(max, rear.Position.Y);
            }
            RenderingServer.FramePostDraw += SampleRear;
            try
            {
                foreach (string card in hands[1].Skip(hands[0].Length))
                    await RunConsoleCmdAsync(Sts2, "CardConsoleCmd", player, [card, "Hand"]);
                await WaitFramesAsync(tree, 60);
            }
            finally { RenderingServer.FramePostDraw -= SampleRear; }
            if (min < start - 1f || max > start + 1f)
                failures.Add($"back row moved from {start:F1} during draw ({min:F1} to {max:F1})");
            await CheckCrowdedHand(count, hands[1].Length);
        }
        Call(player, "AddToMaxPotionCount", 10 - (int)Prop(player, "MaxPotionCount")!);
        await WaitFramesAsync(tree, 60);
        await CheckCrowdedHand(5, hands[1].Length, expectedSlots: 10);
        await TrimHandToAsync(Sts2, player, hands[0]);
        await WaitFramesAsync(tree, 45);
        var fiveRows = InspectEnemies();

        // Record survivors (badges 1, 3, 4, 5) before killing slot 2 (index 1).
        var survivorPositions = new Dictionary<ulong, (float X, int Badge)>();
        for (int i = 0; i < fiveRows.Count; i++)
        {
            if (i == 1) continue;
            survivorPositions[fiveRows[i].Enemy.GetInstanceId()] = (fiveRows[i].CenterX, fiveRows[i].Badge);
        }
        object victimEntity = Prop(fiveRows[1].Enemy, "Entity")!;
        Type creatureCmd = GameType("MegaCrit.Sts2.Core.Commands.CreatureCmd");
        await (Task)CallStatic(creatureCmd, "Kill", victimEntity, false)!;
        await WaitFramesAsync(tree, 60);

        var afterDeath = InspectEnemies();
        bool deathStable = AreBadgesMonotonic(afterDeath, [1, 3, 4, 5]) &&
            afterDeath.All(r => survivorPositions.TryGetValue(r.Enemy.GetInstanceId(), out var prev) &&
                prev.Badge == r.Badge && MathF.Abs(prev.X - r.CenterX) <= 12f);
        await Check("portrait-5-after-death", deathStable, $"enemies=[{FormatRows(afterDeath)}]");

        // Summon a replacement rat and verify it reuses slot 2 without moving survivors.
        await AddRatsToCountAsync(tree, 5);
        await WaitFramesAsync(tree, 60);
        var afterSummon = InspectEnemies();
        bool summonStable = AreBadgesMonotonic(afterSummon, [1, 2, 3, 4, 5]) &&
            afterSummon.Where(r => r.Badge != 2).All(r =>
                survivorPositions.TryGetValue(r.Enemy.GetInstanceId(), out var prev) &&
                prev.Badge == r.Badge && MathF.Abs(prev.X - r.CenterX) <= 12f);
        await Check("portrait-5-after-summon", summonStable, $"enemies=[{FormatRows(afterSummon)}]");

        // Live switch to Landscape: order badges must be removed and ZIndex/ZAsRelative restored.
        await TogglePortraitOffMidRunAsync(tree, Sts2);
        await WaitFramesAsync(tree, 50);
        var landscapeRows = InspectEnemies();
        var safe = LandscapeSafeArea.Measure(tree.Root);
        var bars = Descendants(tree.Root).OfType<Control>().Where(c => c.GetType().Name == "NHealthBar" && c.IsVisibleInTree())
            .Select(c => CanvasRectOf(c.GetNode<Control>("%HpBarContainer"))).ToList();
        bool restored = landscapeRows.Count == 5 && bars.Count >= 5 && bars.All(r => InsideSafe(r, safe)) &&
            landscapeRows.All(r => r.CenterX > safe.Left && r.CenterX < safe.Right) &&
            landscapeRows.Select(r => MathF.Round(r.CenterX)).Distinct().Count() == 5 &&
            landscapeRows.All(r => r.Badge == 0 && r.DisplayRel && r.IntentRel && r.DisplayZ == 0 && r.IntentZ == 0);
        await Check("portrait-landscape-restore", restored, $"enemies=[{FormatRows(landscapeRows)}] bars={string.Join(",", bars)}");

        GD.Print($"Portrait combat clarity results: {string.Join(" | ", results)}");
        if (failures.Count > 0)
            throw new InvalidOperationException($"Portrait combat clarity failed: {string.Join(", ", failures)}");
    }

    private static Rect2 BarAndBadge(Control enemy)
    {
        var display = enemy.GetNode<Control>("%HealthBar");
        return CanvasRectOf(display.GetNode<Control>("HealthBar/HpBarContainer"))
            .Merge(CanvasRectOf(display.GetNode<Control>("PortraitOrderBadge")));
    }

    private static bool Separate(IReadOnlyList<Rect2> rects)
    {
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
                if (rects[i].Intersects(rects[j])) return false;
        return true;
    }
}
