using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

/// <summary>
/// Simulator proof that an event option which would kill the player shows the game's red glow around its row. The player is
/// left at 1 HP and the Abyssal Baths opens, whose Immerse costs 1 HP. The glow is a rect centred on the row and drawn
/// behind it, 402 units taller than the row in the game's own layout; the step checks it keeps that margin on the taller
/// phone rows, that it is lit on the lethal option only, and takes a screenshot.
/// </summary>
internal static partial class PortraitProof
{
    private const float KillGlowMargin = 402f;

    private static async Task RunEventKillGlowAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, characterIndex: 0, fivePotions: false, thirtyRelics: false, pageTwo: false, closeRelicHover: true);
        await WaitFramesAsync(tree, 90);
        Call((Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!, "Close", false);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 20);

        // The game decides whether to light the glow when the option appears, so the HP is set before the event opens.
        Call(Prop(player, "Creature")!, "SetCurrentHpInternal", 1m);
        await RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, ["ABYSSAL_BATHS"]);
        await WaitFramesAsync(tree, 150);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 30);

        var rows = new List<string>();
        bool lethalLit = false, othersDark = true, marginsKept = true;
        int lethal = 0;
        foreach (Control option in OptionButtons(tree))
        {
            Control flash = option.GetNode<Control>("RedFlash");
            bool kills = Prop(option, "Option") is { } model && Prop(model, "WillKillPlayer") is Delegate test &&
                         test.DynamicInvoke(Prop(Prop(option, "Event")!, "Owner")) is true;
            float alpha = flash.Modulate.A;
            float margin = flash.Size.Y - option.Size.Y;
            if (kills)
            {
                lethal++;
                lethalLit |= alpha > 0f;
                marginsKept &= Math.Abs(margin - KillGlowMargin) < 1f;
            }
            else othersDark &= alpha == 0f;
            rows.Add($"{CanvasRect(option)} kills={kills} alpha={alpha:F2} glowMargin={margin:F0}");
        }
        bool passed = lethal == 1 && lethalLit && othersDark && marginsKept;
        await TouchStepAsync(tree, "event-kill-glow", $"passed={passed} hp={Prop(Prop(player, "Creature")!, "CurrentHp")} {string.Join("; ", rows)}", []);
        GD.Print($"Event kill glow results: passed={passed}");
        if (!passed) throw new InvalidOperationException("The lethal event option's red glow is missing or hidden: " + string.Join("; ", rows));
    }
}
