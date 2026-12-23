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
    /// In landscape, in both screen fits, enters every fight of three or more enemies with five- and eight-card hands and
    /// checks that End Turn's touch area stays at least 8 points from every enemy's health bar and intents.
    /// </summary>
    private static async Task RunLandscapeEndTurnAsync(SceneTree tree, NGame game)
    {
        ClearNextStepFile();
        await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        Call(StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        var results = new List<string>();
        var failures = new List<string>();
        string[] five = ["STRIKE_IRONCLAD", "BASH", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD", "DEFEND_IRONCLAD"];
        string[] eight = [.. five, "STRIKE_IRONCLAD", "DEFEND_IRONCLAD", "STRIKE_IRONCLAD"];

        // 8 points on an iPhone 11 Pro, at 375 points per 1080 canvas units.
        const float Clearance = 24f;
        static float Gap(Rect2 a, Rect2 b) => Math.Max(
            Math.Max(a.Position.X - b.End.X, b.Position.X - a.End.X),
            Math.Max(a.Position.Y - b.End.Y, b.Position.Y - a.End.Y));
        static string R(Rect2 r) => $"[{r.Position.X:F0},{r.Position.Y:F0} {r.Size.X:F0}x{r.Size.Y:F0}]";

        async Task MeasureAsync(string fit, string fight)
        {
            foreach (string[] hand in new[] { five, eight })
            {
                await TrimHandToAsync(Sts2, player, hand);
                await SetPlayerEnergyAsync(Sts2, player, 3m);
                await WaitFramesAsync(tree, 60);

                Control? endTurn = Descendants(tree.Root).OfType<Control>()
                    .FirstOrDefault(c => c.Name == "EndTurnButton" && c.IsVisibleInTree());
                Rect2 drawn = endTurn != null ? CanvasRectOf(endTurn) : default;
                Rect2 touch = endTurn != null ? TouchRectOf(endTurn) : default;
                var covered = new List<string>();
                int enemies = 0, intents = 0;
                var bars = new List<Rect2>();
                Rect2 bounds = ScreenBounds(tree).Grow(1f);
                float nearest = float.MaxValue;
                foreach (Control enemy in GetLivingEnemyNodes(tree))
                {
                    enemies++;
                    var parts = new List<(string Kind, Rect2 Rect)>();
                    // The health bar's root has no size; the bar itself is its HpBarContainer.
                    parts.AddRange(Descendants(enemy).OfType<Control>()
                        .Where(c => c.GetType().Name == "NHealthBar" && c.IsVisibleInTree())
                        .Select(c => ("hp", CanvasRectOf(c.GetNodeOrNull<Control>("%HpBarContainer") ?? c))));
                    parts.AddRange(Descendants(enemy).OfType<Control>()
                        .Where(c => c.GetType().Name == "NIntent" && c.IsVisibleInTree())
                        .Select(c => ("intent", CanvasRectOf(c))));
                    foreach ((string kind, Rect2 rect) in parts.Where(p => p.Rect.HasArea()))
                    {
                        if (kind == "hp") bars.Add(rect); else intents++;
                        float gap = Gap(touch, rect);
                        nearest = Math.Min(nearest, gap);
                        if (gap < Clearance)
                            covered.Add($"{enemy.Name}:{kind}{R(rect)}gap={gap:F0}");
                    }
                }

                string step = $"end-turn-{fit}-{fight}-{hand.Length}";
                bool visible = enemies > 0 && bars.Count == enemies && bars.All(r => bounds.Encloses(r)) && Separate(bars);
                bool passed = endTurn != null && visible && covered.Count == 0;
                if (!passed) failures.Add(step);
                await TouchStepAsync(tree, step,
                    $"passed={passed} fit={SafeAreaCanvas.ScreenFit} endTurn={R(drawn)} touch={R(touch)} nearest={nearest:F0} enemies={enemies} bars={bars.Count} intents={intents} visible={visible} " +
                    $"hp=[{string.Join(", ", bars.Select(R))}] covered=[{string.Join(" ", covered)}]",
                    results);
            }
        }

        async Task WinAsync()
        {
            await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
            await WaitFramesAsync(tree, 90);
            Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");
            await WaitFramesAsync(tree, 25);
        }

        async Task SetFitAsync(int fit)
        {
            await OpenInRunGraphicsAsync(tree);
            await StepPaginatorAsync(tree, "PhoneScreenFit", fit, expectPortrait: null);
            CloseCapstone(Sts2);
            await WaitFramesAsync(tree, 25);
        }

        foreach ((int fitIndex, string fit) in new[] { (0, "safe"), (1, "full") })
        {
            await SetFitAsync(fitIndex);
            // The slime fights pick their slimes from the seed, so each is entered with several.
            (string Fight, ulong Seed)[] fights =
            [
                ("SLIMES_WEAK", 42UL), ("SLIMES_WEAK", 7UL), ("SLIMES_WEAK", 99UL),
                ("SLIMES_NORMAL", 42UL), ("SLIMES_NORMAL", 7UL), ("SLIMES_NORMAL", 99UL),
                ("NIBBITS_NORMAL", 42UL), ("THE_KIN_BOSS", 42UL),
            ];
            foreach ((string fight, ulong seed) in fights)
            {
                await EnterEncounterAsync(Sts2, tree, player, fight, seed);
                await WaitFramesAsync(tree, 80);
                DismissFtues(tree, Sts2);
                await MeasureAsync(fit, $"{fight.ToLowerInvariant().Replace('_', '-')}-{seed}");
                await WinAsync();
            }

            await EnterEncounterAsync(Sts2, tree, player, "TWO_TAILED_RATS_NORMAL", 42UL);
            await WaitFramesAsync(tree, 80);
            await AddRatsToCountAsync(tree, 4);
            await MeasureAsync(fit, "rats-4");
            await AddRatsToCountAsync(tree, 5);
            await MeasureAsync(fit, "rats-5");
            await WinAsync();
        }
        await SetFitAsync(0);

        GD.Print("Landscape End Turn results: " + string.Join(" | ", results));
        if (failures.Count > 0)
            throw new InvalidOperationException("Landscape End Turn failed: " + string.Join(", ", failures));
    }
}
