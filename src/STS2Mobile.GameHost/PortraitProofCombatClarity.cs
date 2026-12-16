using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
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
            return rules.GetThemeFontSize("normal_font_size") * Math.Abs(rules.GetGlobalTransformWithCanvas().Scale.Y) * 375f / 1080f;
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

        // 1. Two-enemy fight: strict left-to-right, no order badges, HandIndex hidden, raised portrait reading cards (5 & 8 cards).
        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"]);
        await SetPlayerEnergyAsync(Sts2, player, 3m);
        await WaitFramesAsync(tree, 60);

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
            int energy = EnergyOf(player);
            int bashIdx = holders.FindIndex(h => CardName(h) == "Bash");
            Control bash = holders[bashIdx];
            await TapAsync(tree, PointOnCard(bash, 0.25f, 0.35f));
            await WaitFramesAsync(tree, 35);

            Rect2 bashRect = CardRect(bash);
            List<Rect2> intents = VisibleIntents();
            int covered = intents.Count(i => bashRect.Intersects(i));
            float pts = RulesPoints(bash);
            float minPts = holders.Count <= 5 ? 11.0f : 10.5f;
            bool raisedOk = PhoneTouchCards.RaisedHolder == bash && pts >= minPts && intents.Count > 0 && covered == 0 && EnergyOf(player) == energy;
            await Check($"portrait-read-{holders.Count}", raisedOk,
                $"card={CardName(bash)} rules={pts:F1}pt rect=[{bashRect.Position.X:F0},{bashRect.Position.Y:F0} {bashRect.Size.X:F0}x{bashRect.Size.Y:F0}] intents={intents.Count} covered={covered} energy={EnergyOf(player)}");

            // Switch to neighbour card directly, then dismiss with an outside tap.
            Control neighbour = holders[bashIdx + 1];
            await TapAsync(tree, PointOnCard(neighbour, 0.25f, 0.35f));
            await WaitFramesAsync(tree, 30);
            bool switched = PhoneTouchCards.RaisedHolder == neighbour && EnergyOf(player) == energy;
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

        var kinRows = InspectEnemies();
        bool kinOk = AreBadgesMonotonic(kinRows, [1, 2, 3]) &&
            kinRows[0].Z == 1 && kinRows[1].Z == 0 && kinRows[2].Z == 1;
        await Check("portrait-3-the-kin", kinOk, $"enemies=[{FormatRows(kinRows)}]");

        // Tap the middle enemy to inspect its combat tooltip and verify no enemy intent is covered.
        await TapAsync(tree, EnemyCentre(kinRows[1].Enemy));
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
        bool tipOk = tipRects.Count > 0 && kinIntents.Count > 0 && tipCoveredIntents == 0;
        await Check("portrait-3-tooltip", tipOk,
            $"tips={tipRects.Count} intents={kinIntents.Count} coveredIntents={tipCoveredIntents} rect={(tipRects.Count > 0 ? $"[{tipRects[0].Position.X:F0},{tipRects[0].Position.Y:F0} {tipRects[0].Size.X:F0}x{tipRects[0].Size.Y:F0}]" : "none")}");

        await TapAsync(tree, dismissSpot);
        await WaitFramesAsync(tree, 20);
        await WinAndClearAsync();

        // 3. Four- and five-enemy encounters, mid-fight death badge pinning, mid-fight summon slot reuse, and landscape cleanup.
        await EnterEncounterAsync(Sts2, tree, player, "TWO_TAILED_RATS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 80);

        Type combatMgrType = Sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager", throwOnError: true)!;
        object mgr = combatMgrType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        object combatState = combatMgrType.GetMethod("DebugOnlyGetState")!.Invoke(mgr, null)!;
        Type ratType = Sts2.GetType("MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat", throwOnError: true)!;
        Type creatureCmd = Sts2.GetType("MegaCrit.Sts2.Core.Commands.CreatureCmd", throwOnError: true)!;
        MethodInfo addRat = creatureCmd.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Add" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
            .MakeGenericMethod(ratType);

        async Task SpawnRatToCountAsync(int targetCount, string? preferredSlot = null)
        {
            string[] candidates = preferredSlot != null
                ? [preferredSlot, "first", "second", "third", "fourth", "fifth"]
                : ["first", "second", "third", "fourth", "fifth"];
            foreach (string slotName in candidates.Distinct())
            {
                if (GetLivingEnemyNodes(tree).Count >= targetCount) break;
                try
                {
                    if (addRat.Invoke(null, [combatState, slotName]) is Task t)
                        await t;
                    await WaitFramesAsync(tree, 45);
                }
                catch (Exception)
                {
                    // Slot already occupied; try the next slot name.
                }
            }
        }

        await SpawnRatToCountAsync(4);
        await WaitFramesAsync(tree, 45);
        var fourRows = InspectEnemies();
        bool fourOk = AreBadgesMonotonic(fourRows, [1, 2, 3, 4]) &&
            fourRows[0].Z == 1 && fourRows[1].Z == 0 && fourRows[2].Z == 1 && fourRows[3].Z == 0;
        await Check("portrait-4-enemies", fourOk, $"enemies=[{FormatRows(fourRows)}]");

        await SpawnRatToCountAsync(5);
        await WaitFramesAsync(tree, 45);
        var fiveRows = InspectEnemies();
        bool fiveOk = AreBadgesMonotonic(fiveRows, [1, 2, 3, 4, 5]) &&
            fiveRows[0].Z == 1 && fiveRows[1].Z == 0 && fiveRows[2].Z == 1 && fiveRows[3].Z == 0 && fiveRows[4].Z == 1;
        await Check("portrait-5-enemies", fiveOk, $"enemies=[{FormatRows(fiveRows)}]");

        // Record survivors (badges 1, 3, 4, 5) before killing slot 2 (index 1).
        var survivorPositions = new Dictionary<ulong, (float X, int Badge)>();
        for (int i = 0; i < fiveRows.Count; i++)
        {
            if (i == 1) continue;
            survivorPositions[fiveRows[i].Enemy.GetInstanceId()] = (fiveRows[i].CenterX, fiveRows[i].Badge);
        }
        object victimEntity = Prop(fiveRows[1].Enemy, "Entity")!;
        string? freedSlotName = victimEntity.GetType().GetProperty("SlotName", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(victimEntity) as string;
        await (Task)CallStatic(creatureCmd, "Kill", victimEntity, false)!;
        await WaitFramesAsync(tree, 60);

        var afterDeath = InspectEnemies();
        bool deathStable = AreBadgesMonotonic(afterDeath, [1, 3, 4, 5]) &&
            afterDeath.All(r => survivorPositions.TryGetValue(r.Enemy.GetInstanceId(), out var prev) &&
                prev.Badge == r.Badge && MathF.Abs(prev.X - r.CenterX) <= 12f);
        await Check("portrait-5-after-death", deathStable, $"enemies=[{FormatRows(afterDeath)}]");

        // Summon a replacement rat and verify it reuses slot 2 without moving survivors.
        await SpawnRatToCountAsync(5, freedSlotName);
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
        bool restored = landscapeRows.Count == 5 &&
            landscapeRows.All(r => r.Badge == 0 && r.DisplayRel && r.IntentRel && r.DisplayZ == 0 && r.IntentZ == 0);
        await Check("portrait-landscape-restore", restored, $"enemies=[{FormatRows(landscapeRows)}]");

        GD.Print($"Portrait combat clarity results: {string.Join(" | ", results)}");
        if (failures.Count > 0)
            throw new InvalidOperationException($"Portrait combat clarity failed: {string.Join(", ", failures)}");
    }
}
