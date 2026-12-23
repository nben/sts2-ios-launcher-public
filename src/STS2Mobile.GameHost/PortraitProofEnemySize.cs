using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// <c>enemy-size</c>: small and medium portrait fights as the Ironclad (Nibbits, the Kin, two slime groups, four and five
/// rats, Nibbits under a two-row hand). <c>enemy-size-bosses</c>: large ones as The Fool with thirty relics (the Waterfall
/// Giant, the Queen, the Phrog Parasite). Each step logs every creature's drawn size and feet and waits for the host's
/// screenshot.
/// </summary>
internal static partial class PortraitProof
{
    private static async Task RunEnemySizeAsync(SceneTree tree, NGame game, bool bosses)
    {
        ClearNextStepFile();
        await EnsurePortraitAsync(tree, game);
        var characters = ModelDbList("AllCharacters").ToList();
        int character = bosses ? Math.Max(0, characters.FindIndex(c => c.GetType().Name == "Fool")) : 0;
        object player = await StartProofRunAsync(tree, game, characterIndex: character, fivePotions: false, thirtyRelics: bosses,
            pageTwo: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 60);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);
        var results = new List<string>();

        async Task ShootAsync(string step)
        {
            DismissFtues(tree, Sts2);
            await WaitFramesAsync(tree, 30);
            await TouchStepAsync(tree, step, DescribeCreatureSizes(tree), results);
        }

        async Task WinAsync()
        {
            await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
            await WaitFramesAsync(tree, 90);
            Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
            await WaitFramesAsync(tree, 25);
        }

        string[] fights = bosses
            ? ["WATERFALL_GIANT_BOSS", "QUEEN_BOSS", "PHROG_PARASITE_ELITE"]
            : ["NIBBITS_NORMAL", "THE_KIN_BOSS", "SLIMES_WEAK", "SLIMES_NORMAL"];
        foreach (string fight in fights)
        {
            await EnterEncounterAsync(Sts2, tree, player, fight, 42UL);
            await WaitFramesAsync(tree, 120);
            await ShootAsync("size-" + fight.ToLowerInvariant().Replace('_', '-'));
            await WinAsync();
        }
        if (bosses)
        {
            GD.Print("Enemy size results: " + string.Join(" | ", results));
            return;
        }

        await EnterEncounterAsync(Sts2, tree, player, "TWO_TAILED_RATS_NORMAL", 42UL);
        await WaitFramesAsync(tree, 80);
        await AddRatsToCountAsync(tree, 4);
        await ShootAsync("size-rats-4");
        await AddRatsToCountAsync(tree, 5);
        await ShootAsync("size-rats-5");
        await WinAsync();

        await EnterEncounterAsync(Sts2, tree, player, "NIBBITS_NORMAL", 42UL);
        await TrimHandToAsync(Sts2, player, ["STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD",
            "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "BASH"]);
        await WaitFramesAsync(tree, 60);
        await ShootAsync("size-nibbits-two-rows");
        await WinAsync();
        GD.Print("Enemy size results: " + string.Join(" | ", results));
    }

    private static async Task AddRatsToCountAsync(SceneTree tree, int count)
    {
        Type combatMgrType = Sts2.GetType("MegaCrit.Sts2.Core.Combat.CombatManager", throwOnError: true)!;
        object mgr = combatMgrType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        object combatState = combatMgrType.GetMethod("DebugOnlyGetState")!.Invoke(mgr, null)!;
        Type ratType = Sts2.GetType("MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat", throwOnError: true)!;
        MethodInfo addRat = Sts2.GetType("MegaCrit.Sts2.Core.Commands.CreatureCmd", throwOnError: true)!
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Add" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
            .MakeGenericMethod(ratType);
        static string Slot(Control enemy) => Prop(Prop(enemy, "Entity")!, "SlotName") as string
            ?? throw new InvalidOperationException("Rat has no encounter slot.");
        foreach (string slot in new[] { "first", "second", "third", "fourth", "fifth" })
        {
            var living = GetLivingEnemyNodes(tree);
            if (living.Count >= count) break;
            if (living.Any(c => Slot(c) == slot)) continue;
            await (Task)addRat.Invoke(null, [combatState, slot])!;
            await WaitFramesAsync(tree, 45);
        }
        var slots = GetLivingEnemyNodes(tree).Select(Slot).ToArray();
        if (slots.Length != count || slots.Distinct().Count() != count)
            throw new InvalidOperationException($"Expected {count} separate rats, found slots {string.Join(", ", slots)}.");
    }

    /// <summary>Each creature's scale, its visuals' size at scale 1, its drawn visuals on the canvas and its feet.</summary>
    private static string DescribeCreatureSizes(SceneTree tree)
    {
        var parts = new List<string>();
        foreach (Control c in Descendants(tree.Root).OfType<Control>().Where(n => n.GetType().Name == "NCreature" && n.IsVisibleInTree()))
        {
            object? entity = Prop(c, "Entity");
            bool isPlayer = entity != null && Prop(entity, "IsPlayer") is true;
            string name = entity == null ? c.Name.ToString() : (Prop(entity, "Monster")?.GetType().Name ?? (isPlayer ? "player" : c.Name.ToString()));
            Control? bounds = Prop(c, "Visuals") is Node visuals ? Prop(visuals, "Bounds") as Control : null;
            Vector2 feet = c.GetGlobalTransformWithCanvas().Origin;
            string drawn = bounds == null ? "?" : CanvasRect(bounds);
            string raw = bounds == null ? "?" : $"{bounds.Size.X:F0}x{bounds.Size.Y:F0}";
            parts.Add($"{name}:x{c.Scale.X:F2} raw={raw} drawn={drawn} feet=({feet.X:F0},{feet.Y:F0})");
        }
        return $"creatures={parts.Count} {string.Join(" ", parts)} {DescribeIntentClashes(tree)}";
    }

    /// <summary>Each enemy intent that covers another enemy's health bar, by the two enemies' places from the left.</summary>
    private static string DescribeIntentClashes(SceneTree tree)
    {
        List<Control> enemies = GetLivingEnemyNodes(tree)
            .OrderBy(e => e.GetGlobalTransformWithCanvas().Origin.X).ToList();
        var clashes = new List<string>();
        for (int i = 0; i < enemies.Count; i++)
        {
            List<Rect2> intents = Descendants(enemies[i]).OfType<Control>()
                .Where(c => c.GetType().Name == "NIntent" && c.IsVisibleInTree()).Select(CanvasRectOf).ToList();
            for (int j = 0; j < enemies.Count; j++)
            {
                if (i == j || (enemies[j].GetNodeOrNull<Control>("%HealthBar") ?? enemies[j].GetNodeOrNull<Control>("HealthBar")) is not Control bar)
                    continue;
                Rect2 barRect = CanvasRectOf(bar);
                if (intents.Any(r => r.Intersects(barRect)))
                    clashes.Add($"{i + 1}>{j + 1}");
            }
        }
        return $"clashes={clashes.Count}[{string.Join(",", clashes)}]";
    }
}
