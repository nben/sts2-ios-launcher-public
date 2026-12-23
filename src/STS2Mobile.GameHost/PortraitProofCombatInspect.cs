using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static bool CombatTipsClear(SceneTree tree, IReadOnlyCollection<Rect2> tips, out string detail)
    {
        Rect2 safe = ScreenBounds(tree).Grow(1f);
        float top = SafeAreaCanvas.IsPortrait
            ? PortraitLayout.ComputeCapHeight(tree.Root) + PortraitBands.TopBarHeight
            : LandscapeLayoutMath.TopBarHeight;
        var covered = new HashSet<string>();
        foreach (Control c in Descendants(tree.Root).OfType<Control>().Where(c => c.IsVisibleInTree()))
        {
            string type = c.GetType().Name;
            Rect2 rect = type switch
            {
                "NEndTurnButton" => TouchRectOf(c),
                "NRelicInventoryHolder" when SafeAreaCanvas.IsPortrait => TouchRectOf(c),
                _ when c.Name == "PortraitRelicPager" => TouchRectOf(c),
                "NEnergyCounter" or "NIntent" or "NPower" => CanvasRectOf(c),
                "NStarCounter" => CanvasRectOf(c).Merge(CanvasRectOf(c.GetNode<Control>("%CountLabel"))),
                "NHealthBar" => CanvasRectOf(c.GetNode<Control>("%HpBarContainer")),
                "NOrb" => CanvasRectOf(c.GetNode<Control>("Bounds")),
                "NHandCardHolder" => CanvasRectOf(c.GetNodeOrNull<Control>("%Hitbox") ?? c),
                _ => default,
            };
            if (rect.HasArea() && tips.Any(t => t.Intersects(rect))) covered.Add(type);
        }
        detail = $"top={top} panels={string.Join(",", tips)} covered={string.Join(",", covered)}";
        return tips.Count > 0 && tips.All(t => t.Position.Y >= top - 1f && safe.Encloses(t)) && covered.Count == 0;
    }

    private static async Task RunInspectCombatAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, FindCharacterIndex(Sts2, "Necrobinder"),
            fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
        await EnterEncounterAsync(Sts2, tree, player, portrait ? "NIBBITS_NORMAL" : "CHOMPERS_NORMAL", 42UL);
        await SummonOstyAndChannelOrbsAsync(Sts2, player);
        await RunConsoleCmdAsync(Sts2, "ApplyPowerConsoleCmd", player, ["STRENGTH_POWER", "2", "0"]);
        object context = Activator.CreateInstance(GameType("MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext"))!;
        object[] discards = HandHolders(tree).DistinctBy(CardId).Take(2).Select(h => Prop(h, "CardModel")!).ToArray();
        foreach (object card in discards)
            await (Task)CallStatic(GameType("MegaCrit.Sts2.Core.Commands.CardCmd"), "Discard", context, card)!;
        await WaitFramesAsync(tree, 60);

        var results = new List<string>();
        var failures = new List<string>();
        IEnumerable<Control> Visible(string type) => Descendants(tree.Root).OfType<Control>()
            .Where(c => c.GetType().Name == type && c.IsVisibleInTree());
        float points = (float)SafeAreaCanvas.ShortEdgePoints();
        float units = portrait ? tree.Root.GetVisibleRect().Size.X / (points > 0 ? points : LandscapeLayoutMath.PhoneBaselineShortEdgePoints)
            : LandscapeSafeArea.Measure(tree.Root).EffectiveUnitsPerPoint;
        float FontPoints(Label label) =>
            label.GetThemeFontSize("font_size") * Math.Abs(label.GetGlobalTransformWithCanvas().Scale.Y) / units;
        float OrbPoints() => Visible("NOrb").SelectMany(Descendants).OfType<Label>()
            .Where(l => l.IsVisibleInTree() && l.Text.Any(char.IsDigit)).Select(FontPoints).DefaultIfEmpty().Min();
        async Task Check(string step, bool passed, string details)
        {
            if (!passed) failures.Add(step);
            await TouchStepAsync(tree, step, $"passed={passed} {details}", results);
        }
        async Task CheckTips(string step, Vector2 point, Control owner)
        {
            await TapAsync(tree, point);
            await WaitFramesAsync(tree, 30);
            Control? tip = Visible("NHoverTipSet").FirstOrDefault(c => Field(c, "_owner") as Control == owner);
            var descriptions = tip == null ? [] : Descendants(tip).OfType<RichTextLabel>()
                .Where(label => label.IsVisibleInTree() && label.Name == "Description" && label.GetParsedText().Length > 0).ToArray();
            float size = descriptions.Select(label => label.GetThemeFontSize("normal_font_size") *
                label.GetGlobalTransformWithCanvas().Y.Length() * ProofPointsPerUnit(tree.Root)).DefaultIfEmpty().Min();
            bool held = InCardPlay(tree);
            bool clear = CombatTipsClear(tree, await DrawnTipsFor(tree, owner), out string detail);
            bool phonePortrait = SafeAreaCanvas.IsPortrait && points < LandscapeLayoutMath.DesktopShortEdgePoints;
            bool fits = descriptions.All(d => d.GetContentHeight() <= d.Size.Y + 2f && d.GetContentWidth() <= d.Size.X + 2f);
            await Check(step, size > 0f && (phonePortrait || size >= 11f) && fits && !held && clear,
                $"owner-match={tip != null} descriptions={descriptions.Length} font={size:F1}pt fits={fits} held={held} {detail}");
        }

        List<Control> enemies = GetLivingEnemyNodes(tree);
        if (!portrait)
        {
            Label[] hp = enemies.Select(enemy => Descendants(enemy).OfType<Label>()
                .Single(label => label.Name == "HpLabel" && label.IsVisibleInTree())).ToArray();
            RichTextLabel value = enemies.SelectMany(Descendants).OfType<RichTextLabel>()
                .First(label => label.Name == "Value" && label.IsVisibleInTree() && label.GetParsedText().Count(char.IsDigit) >= 2);
            var safe = LandscapeSafeArea.Measure(tree.Root);
            float hpUnits = hp.Min(FontPoints) * units;
            bool readable = hp.Length == 2 && hp.Select((label, i) => InsideSafe(CanvasRectOf(label), safe) &&
                label.Text.Split('/')[0].Trim() == CreatureHp(enemies[i]).ToString() &&
                label.GetThemeFont("font").GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X <= label.Size.X + 1f).All(ok => ok);
            await Check("inspect-enemy-readouts", readable && hpUnits >= safe.ReadableFontUnits - 0.01f &&
                InsideSafe(CanvasRectOf(value), safe),
                $"hp={string.Join(", ", hp.Select(label => label.Text))} multi={value.GetParsedText()} minFont={hpUnits:F1}");
        }
        for (int i = 0; i < 2; i++)
        {
            Control enemy = enemies[i];
            var hitbox = (Control)Prop(enemy, "Hitbox")!;
            await CheckTips("inspect-intent-" + (i + 1), EnemyCentre(enemy), hitbox);
        }
        Control power = Visible("NPower").First(c => Prop(c, "Model")?.GetType().Name == "StrengthPower");
        Control powerOwner = Visible("NCreature").First(c => Equals(Prop(c, "Entity"), Prop(Prop(power, "Model")!, "Owner")));
        var strength = power.GetNode<Label>("AmountLabel");
        float orbPoints = OrbPoints();
        await Check("inspect-amounts", strength.IsVisibleInTree() && strength.Text.Contains('2') &&
            FontPoints(strength) >= 11f && orbPoints >= 11f,
            $"strength={strength.Text} size={FontPoints(strength):F1}pt orb={orbPoints:F1}pt");
        await CheckTips("inspect-status", CentreOf(power), (Control)Prop(powerOwner, "Hitbox")!);
        var occupied = Visible("NOrb").Where(o => Prop(o, "Model") != null)
            .Select(o => o.GetNode<Control>("Bounds")).OrderBy(o => CentreOf(o).X).ToArray();
        await CheckTips("inspect-orb", CentreOf(occupied[^1]), occupied[^1]);
        await CheckTips("inspect-left-orb", CentreOf(occupied[0]), occupied[0]);
        var starter = Visible("NRelicInventoryHolder").First();
        var relicHit = TouchRectOf(starter);
        Control nearest = occupied.OrderBy(b => CentreOf(b).DistanceTo(relicHit.GetCenter())).First();
        await CheckTips("inspect-orb-beside-relic", CentreOf(nearest), nearest);
        await TapAsync(tree, CentreOf(starter));
        await WaitFramesAsync(tree, 45);
        Control? inspectRelic = FindScreen(tree, "NInspectRelicScreen");
        object? inspected = inspectRelic != null && Field(inspectRelic, "_relics") is IEnumerable relics
            ? relics.Cast<object>().ElementAtOrDefault(Convert.ToInt32(Field(inspectRelic, "_index"))) : null;
        await Check("inspect-relic-beside-orbs", inspected?.GetType().Name == RelicName(starter) &&
            occupied.All(o => !CanvasRectOf(o).Intersects(relicHit)),
            $"relic={inspected?.GetType().Name} hit={relicHit} orb={CanvasRect(nearest)}");
        await TapAsync(tree, tree.Root.GetVisibleRect().Size * new Vector2(0.88f, 0.18f));
        await WaitFramesAsync(tree, 45);
        if (FindScreen(tree, "NInspectRelicScreen") != null)
            throw new InvalidOperationException("The relic inspector stayed open after tapping outside.");
        if (portrait)
        {
            Rect2 canvas = tree.Root.GetVisibleRect();
            Control[] allOrbBounds = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrbX = allOrbBounds.Min(b => CanvasRectOf(b).Position.X);
            float maxOrbX = allOrbBounds.Max(b => CanvasRectOf(b).End.X);
            await Check("inspect-orbs-on-screen", allOrbBounds.Length >= 3 && minOrbX >= 10f && maxOrbX <= canvas.Size.X - 10f,
                $"orbs={allOrbBounds.Length} x={minOrbX:F1}..{maxOrbX:F1}");
        }
        else
        {
            var safe = LandscapeSafeArea.Measure(tree.Root);
            var amounts = Visible("NOrb").SelectMany(Descendants).OfType<Label>()
                .Where(l => l.IsVisibleInTree() && l.Text.Length > 0).Select(CanvasRectOf).ToArray();
            await Check("inspect-orbs-on-screen", occupied.Length >= 3 && occupied.All(o => InsideSafe(CanvasRectOf(o), safe)) &&
                amounts.Length > 0 && amounts.All(r => InsideSafe(r, safe)),
                $"orbs={string.Join(",", occupied.Select(CanvasRect))} amounts={string.Join(",", amounts)}");
        }
        Control pet = Visible("NCreature").First(c => Prop(Prop(c, "Entity")!, "PetOwner") != null);
        await CheckTips("inspect-ally", EnemyCentre(pet), (Control)Prop(pet, "Hitbox")!);

        var hand = HandHolders(tree).Select(h => h.GetInstanceId()).ToArray();
        int energy = EnergyOf(player);
        foreach (string kind in new[] { "Draw", "Discard" })
        {
            Control button = Visible("N" + kind + "PileButton").Single();
            string count = button.GetNode<Label>("CountContainer/Count").Text;
            await TapAsync(tree, CentreOf(button));
            await WaitFramesAsync(tree, 45);
            Control screen = Visible("NCardPileScreen").Single();
            object pile = Prop(screen, "Pile")!;
            object[] models = ((IEnumerable)Prop(pile, "Cards")!).Cast<object>().ToArray();
            Control grid = screen.GetNode<Control>("CardGrid");
            object[] shown = ((IEnumerable)Prop(grid, "CurrentlyDisplayedCards")!).OfType<object>().ToArray();
            string Entry(object card) => (string)Prop(Prop(card, "Id")!, "Entry")!;
            var sortedDraw = models.OrderBy(c => Convert.ToInt32(Prop(c, "Rarity"))).ThenBy(Entry, StringComparer.Ordinal);
            bool ordered = kind == "Discard" ? shown.SequenceEqual(models) && shown.Length == 2 :
                shown.Select(Entry).SequenceEqual(sortedDraw.Select(Entry));
            bool correctPile = kind == Prop(pile, "Type")?.ToString() && shown.Length > 0 && count == shown.Length.ToString();
            int cols = (int)Prop(grid, "Columns")!;
            bool portraitGridOk = !portrait || cols == 3;
            float titlePts = 0f;
            if (portrait && GridHolders(screen).FirstOrDefault() is { } sampleHolder &&
                Prop(sampleHolder, "CardNode") is Control sampleCard && sampleCard.GetNodeOrNull<Label>("%TitleLabel") is { } sampleTitle)
            {
                titlePts = FontPoints(sampleTitle);
                portraitGridOk &= titlePts >= 10.8f;
            }
            await Check("inspect-" + kind.ToLowerInvariant(), correctPile && ordered && portraitGridOk,
                $"pile={Prop(pile, "Type")} count={count} cards={shown.Length} ordered={ordered} cols={cols} titlePt={titlePts:F1}");

            if (portrait && kind == "Draw" && GridHolders(screen).FirstOrDefault() is { } firstCardHolder)
            {
                await TapAsync(tree, CentreOf(firstCardHolder));
                await WaitFramesAsync(tree, 35);
                Control inspect = (Control)Call(game, "GetInspectCardScreen")!;
                await Check("inspect-draw-card-detail", inspect.IsVisibleInTree(), $"inspectVisible={inspect.IsVisibleInTree()}");
                Control backstop = inspect.GetNode<Control>("Backstop");
                Vector2 dismiss = backstop.GetGlobalTransformWithCanvas() * (backstop.Size * new Vector2(0.926f, 0.835f));
                await TapAsync(tree, dismiss);
                await WaitFramesAsync(tree, 35);
            }

            await TapAsync(tree, CentreOf(screen.GetNode<Control>("BackButton")));
            await WaitFramesAsync(tree, 35);
            bool restored = !Visible("NCardPileScreen").Any() && hand.SequenceEqual(HandHolders(tree).Select(h => h.GetInstanceId())) && energy == EnergyOf(player);
            await Check("inspect-back-" + kind.ToLowerInvariant(), restored, $"restored={restored}");
        }

        if (portrait)
        {
            await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
            await WaitFramesAsync(tree, 30);
            await DismissEarlyAccessIfPresentAsync(tree);
            object defect = await StartProofRunAsync(tree, game, FindCharacterIndex(Sts2, "Defect"),
                fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
            await EnterEncounterAsync(Sts2, tree, defect, "NIBBITS_NORMAL", 42UL);
            await RunConsoleCmdAsync(Sts2, "BlockConsoleCmd", defect, ["10"]);
            await WaitFramesAsync(tree, 60);

            Rect2 canvas = tree.Root.GetVisibleRect();
            Control[] threeOrbs = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrb3 = threeOrbs.Length > 0 ? threeOrbs.Min(b => CanvasRectOf(b).Position.X) : -1f;
            float maxOrb3 = threeOrbs.Length > 0 ? threeOrbs.Max(b => CanvasRectOf(b).End.X) : -1f;
            Control? defectCreature = Visible("NCreature").FirstOrDefault(c => Prop(Prop(c, "Entity")!, "IsPlayer") is true);
            Control? blockContainer = defectCreature == null ? null : Descendants(defectCreature).OfType<Control>()
                .FirstOrDefault(c => c.Name == "BlockContainer" && c.IsVisibleInTree());
            Rect2 blockRect = blockContainer != null ? CanvasRectOf(blockContainer) : default;
            int rings = Visible("NOrb").Count(o => Prop(o, "Model") == null &&
                o.GetNodeOrNull<Control>("Outline/EmptySlotRing") is { } ring && ring.IsVisibleInTree() && CanvasRectOf(ring).HasArea());
            await Check("inspect-defect-3-orbs", threeOrbs.Length == 3 && minOrb3 >= 10f && maxOrb3 <= canvas.Size.X - 10f &&
                rings == 2 && OrbPoints() >= 10.9f && blockRect.HasArea() && blockRect.Position.X >= 4f,
                $"orbs={threeOrbs.Length} empty={rings} size={OrbPoints():F1}pt orbX={minOrb3:F1}..{maxOrb3:F1} block={(blockContainer == null ? "none" : CanvasRect(blockContainer))}");

            await TrimHandToAsync(Sts2, defect, Enumerable.Repeat("STRIKE_IRONCLAD", 8).ToArray());
            await WaitFramesAsync(tree, 60);
            if (HandHolders(tree).Count != 8) throw new InvalidOperationException("Expected two rows of cards.");
            Control firstOrb = Visible("NOrb").Single(o => Prop(o, "Model") != null).GetNode<Control>("Bounds");
            await CheckTips("inspect-orb-eight-cards", CentreOf(firstOrb), firstOrb);
            await TapAsync(tree, canvas.Size * new Vector2(0.88f, 0.25f));
            await WaitFramesAsync(tree, 20);

            Type orbCmd = Sts2.GetType("MegaCrit.Sts2.Core.Commands.OrbCmd", throwOnError: true)!;
            await (Task)CallStatic(orbCmd, "AddSlots", defect, 7)!;
            await WaitFramesAsync(tree, 50);
            Control[] tenOrbs = Visible("NOrb").Select(o => o.GetNode<Control>("Bounds")).ToArray();
            float minOrb10 = tenOrbs.Length > 0 ? tenOrbs.Min(b => CanvasRectOf(b).Position.X) : -1f;
            float maxOrb10 = tenOrbs.Length > 0 ? tenOrbs.Max(b => CanvasRectOf(b).End.X) : -1f;
            await Check("inspect-defect-10-orbs", tenOrbs.Length == 10 && minOrb10 >= 10f && maxOrb10 <= canvas.Size.X - 10f,
                $"orbs={tenOrbs.Length} orbX={minOrb10:F1}..{maxOrb10:F1}");
            await FillRelicInventoryAsync(tree, defect, 30);
            await ChannelOrbsAsync(Sts2, defect, context, orbCmd);
            await WaitFramesAsync(tree, 60);
            var hits = Visible("NRelicInventoryHolder").Select(TouchRectOf).ToArray();
            var slots = Visible("NOrb").Select(o => CanvasRectOf(o.GetNode<Control>("Bounds"))).ToArray();
            float fullOrbPoints = OrbPoints();
            await Check("inspect-orbs-full-inventory", hits.Length == 20 && slots.Length == 10 && HandHolders(tree).Count == 8 &&
                fullOrbPoints >= 11f &&
                slots.All(b => !hits.Any(h => b.Intersects(h))),
                $"relics={hits.Length} bottom={hits.Max(h => h.End.Y)} font={fullOrbPoints:F1}pt orbs={string.Join(",", slots)}");
            Control middle = Visible("NOrb").Where(o => Prop(o, "Model") != null)
                .Select(o => o.GetNode<Control>("Bounds")).OrderBy(b => CentreOf(b).Y).First();
            await CheckTips("inspect-orb-full-inventory", CentreOf(middle), middle);
        }

        await (Task)typeof(NGame).GetMethod("ReturnToMainMenu")!.Invoke(game, null)!;
        await WaitFramesAsync(tree, 30);
        await DismissEarlyAccessIfPresentAsync(tree);
        object regent = await StartProofRunAsync(tree, game, FindCharacterIndex(Sts2, "Regent"),
            fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
        await EnterEncounterAsync(Sts2, tree, regent, "NIBBITS_NORMAL", 42UL);
        await RunConsoleCmdAsync(Sts2, "ApplyPowerConsoleCmd", regent, ["STRENGTH_POWER", "2", "0"]);
        await WaitFramesAsync(tree, 60);
        int Stars() => Convert.ToInt32(Prop(Prop(regent, "PlayerCombatState")!, "Stars"));
        int initial = Stars();
        var star = Visible("NStarCounter").Single();
        var starCount = star.GetNode<RichTextLabel>("%CountLabel");
        bool StarsUnchanged() => Stars() == initial && starCount.IsVisibleInTree() && starCount.GetParsedText().Trim() == initial.ToString();
        async Task CheckStars(string step)
        {
            Rect2 counter = CanvasRectOf(star).Merge(CanvasRectOf(starCount));
            Rect2 draw = TouchRectOf(Visible("NDrawPileButton").Single());
            Rect2 energyBox = CanvasRectOf(Visible("NEnergyCounter").Single());
            float starPoints = starCount.GetThemeFontSize("normal_font_size") *
                Math.Abs(starCount.GetGlobalTransformWithCanvas().Scale.Y) * ProofPointsPerUnit(tree.Root);
            bool stacked = !SafeAreaCanvas.IsPortrait && LandscapeSafeArea.Measure(tree.Root).IsDesktopSized;
            bool energyClear = stacked ? counter.Position.Y >= energyBox.End.Y && counter.End.Y <= draw.Position.Y :
                SafeAreaCanvas.IsPortrait || counter.Position.X >= energyBox.End.X;
            await Check(step, initial > 0 && StarsUnchanged() && starPoints >= 11f && ScreenBounds(tree).Encloses(counter) &&
                ScreenBounds(tree).Encloses(energyBox) && !draw.Intersects(counter) && energyClear &&
                HandHolders(tree).All(h => !counter.Intersects(CanvasRectOf(h.GetNode<Control>("%Hitbox")))),
                $"stars={initial} count={starCount.GetParsedText()} bounds={counter} size={starPoints:F1}pt energy={energyBox} draw={draw}");
            await CheckTips(step + "-tip", CentreOf(star), star);
            if (!StarsUnchanged() || Visible("NCardPileScreen").Any()) failures.Add("Stars after tapping the counter");
        }
        await CheckStars("inspect-stars");
        var regentEnemies = GetLivingEnemyNodes(tree);
        for (int i = 0; i < 2; i++)
        {
            var enemy = regentEnemies[i];
            await CheckTips("inspect-stars-intent-" + (i + 1), EnemyCentre(enemy), (Control)Prop(enemy, "Hitbox")!);
            if (!StarsUnchanged()) failures.Add("Stars after inspecting an enemy");
        }
        var buff = Visible("NPower").First(c => Prop(c, "Model")?.GetType().Name == "StrengthPower");
        var hero = Visible("NCreature").First(c => Prop(Prop(c, "Entity")!, "IsPlayer") is true);
        await CheckTips("inspect-stars-status", CentreOf(buff), (Control)Prop(hero, "Hitbox")!);
        if (!StarsUnchanged()) failures.Add("Stars after inspecting Strength");
        foreach (bool next in new[] { !portrait, portrait })
        {
            await TogglePortraitMidRunAsync(tree, Sts2, next);
            await WaitFramesAsync(tree, 60);
            if (SafeAreaCanvas.IsPortrait != next) failures.Add("Stars after rotating");
            await CheckStars(next ? "inspect-stars-portrait" : "inspect-stars-landscape");
        }

        GD.Print("Combat inspection results: " + string.Join("; ", results));
        if (failures.Count > 0) throw new InvalidOperationException("Combat inspection failed: " + string.Join(", ", failures));
    }
}
