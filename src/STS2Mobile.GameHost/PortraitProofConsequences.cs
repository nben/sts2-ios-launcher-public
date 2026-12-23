using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;

namespace STS2Mobile.GameHost;

internal static partial class PortraitProof
{
    private static async Task RunChoiceConsequencesAsync(SceneTree tree, NGame game, bool portrait)
    {
        ClearNextStepFile();
        if (portrait) await EnsurePortraitAsync(tree, game);
        else await EnsureLandscapeAsync(tree, game);
        object player = await StartProofRunAsync(tree, game, 0, false, false, false);
        object run = Prop(player, "RunState")!;
        var map = (Control)StaticProp(GameType(ScreensNs + "Map.NMapScreen"), "Instance")!;
        object room = await EnterFirstRewardFightAsync(tree, map, run);
        var results = new List<string>();
        async Task Check(string step, bool passed, string detail)
        {
            await TouchStepAsync(tree, step, $"passed={passed} {detail}", results);
            if (!passed) throw new InvalidOperationException($"Choice check failed at {step}: {detail}");
        }
        async Task Tap(Control control)
        {
            await TapAsync(tree, CentreOf(control));
            await WaitFramesAsync(tree, 60);
        }
        bool Readable(RichTextLabel label) => label.IsVisibleInTree() && label.GetParsedText().Length > 0 &&
            tree.Root.GetVisibleRect().HasPoint(CanvasRectOf(label).GetCenter());

        Type prefsType = GameType("MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs", "CardSelectorPrefs");
        object prefs = Activator.CreateInstance(prefsType, StaticProp(prefsType, "UpgradeSelectionPrompt"), 1)!;
        Control upgrade = (Control)CallStatic(GameType(ScreensNs + "CardSelection.NDeckUpgradeSelectScreen"), "ShowScreen", DeckCards(player), prefs, run)!;
        await WaitFramesAsync(tree, 60);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 25);
        Control original = GridHolders(upgrade).First(c => tree.Root.GetVisibleRect().HasPoint(CentreOf(c)) && CardName(c) == "StrikeIronclad");
        object model = Prop(original, "CardModel")!;
        await Tap(original);
        Control preview = upgrade.GetNode<Control>("%UpgradeSinglePreviewContainer");
        var displayed = Descendants(preview).OfType<Control>().Where(c => c.GetType().Name == "NCard" && c.IsVisibleInTree()).ToList();
        var descriptions = displayed.Select(c => c.GetNode<RichTextLabel>("%DescriptionLabel")).ToList();
        await Check("consequence-upgrade", displayed.Count == 2 && descriptions.All(Readable) &&
            descriptions.Select(c => c.GetParsedText()).Distinct().Count() == 2 && Prop(model, "IsUpgraded") is false &&
            Prop(preview.GetNode<Control>("Confirm"), "IsEnabled") is true, string.Join(" / ", descriptions.Select(c => c.GetParsedText())));
        await Tap(preview.GetNode<Control>("Cancel"));
        await Check("consequence-upgrade-back", !preview.IsVisibleInTree() && Prop(model, "IsUpgraded") is false, CardName(original));
        Call(StaticProp(GameType(ScreensNs + "Overlays.NOverlayStack"), "Instance")!, "Clear");

        object options = CallStatic(GameType("MegaCrit.Sts2.Core.Runs.CardCreationOptions"), "ForRoom", player, Prop(room, "RoomType"))!;
        object source = Enum.Parse(GameType("MegaCrit.Sts2.Core.Runs.CardCreationSource"), "Encounter");
        object CreateOfferCard(string name) => Call(run, "CreateCard", ModelDbList("AllCards").First(c => c.GetType().Name == name), player)!;
        object blade = CreateOfferCard("BladeDance");
        object[] cards = [CreateOfferCard("Bash"), CreateOfferCard("DefendIronclad"), CreateOfferCard("StrikeIronclad"), blade];
        object offer = NewWithDefaults(GameType("MegaCrit.Sts2.Core.Rewards.CardReward"), TypedList("MegaCrit.Sts2.Core.Models.CardModel", cards), source, player, options);
        Call(room, "AddExtraReward", player, offer);
        await RunConsoleCmdAsync(Sts2, "WinConsoleCmd", player, []);
        await WaitFramesAsync(tree, 180);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 60);
        Control rewards = FindScreen(tree, "NRewardsScreen")!;
        RewardButtonBounds buttons;
        {
            Control natural = RewardButtons(rewards).First(b => RewardKind(b) == "CardReward" && !Equals(Prop(b, "Reward"), offer));
            await Tap(natural);
            Control three = FindScreen(tree, "NCardRewardSelectionScreen")!;
            buttons = await CheckRewardRowAsync(tree, three, player, 3, portrait, Check);
            object[] beforeTaking = DeckCards(player).Cast<object>().ToArray();
            Type expected = Prop(RewardCards(three)[2], "CardModel")!.GetType();
            await Tap(ChooseOf(three)!);
            object[] gained = DeckCards(player).Cast<object>().Except(beforeTaking).ToArray();
            await Check("consequence-take-three", FindScreen(tree, "NCardRewardSelectionScreen") == null &&
                gained.Length == 1 && gained[0].GetType() == expected && DeckCards(player).Count == beforeTaking.Length + 1,
                $"expected={expected.Name} gained={string.Join(",", gained.Select(c => c.GetType().Name))}");
        }
        Control row = RewardButtons(rewards).First(b => Equals(Prop(b, "Reward"), offer));
        var rows = RewardButtons(rewards).Select(b => Prop(b, "Reward")).ToArray();
        bool skipped = false;
        row.Connect("RewardSkipped", Callable.From<Control>(button => skipped = button == row));
        int deck = DeckCards(player).Count;
        object? gold = Prop(player, "Gold");
        await Tap(row);
        Control selection = FindScreen(tree, "NCardRewardSelectionScreen")!;
        await CheckRewardRowAsync(tree, selection, player, 4, portrait, Check, buttons);
        Control holder = RewardCards(selection).Single(c => Equals(Prop(c, "CardModel"), blade));
        Vector2 point = CentreOf(holder);
        SendTouch(tree, point, pressed: true);
        await WaitMsecAsync(tree, 800);
        Control inspect = (Control)Call(game, "GetInspectCardScreen")!;
        Control sourceCard = inspect.GetNode<Control>("Card");
        bool ShowingOffer() => FullInspectOpen(game) && Field(inspect, "_cards") is IList inspected &&
            Field(inspect, "_index") is int index && index >= 0 && index < inspected.Count && Equals(inspected[index], Prop(holder, "CardModel"));
        bool openOnHold = ShowingOffer();
        SendTouch(tree, point, pressed: false);
        await WaitFramesAsync(tree, 45);
        bool openOnRelease = ShowingOffer();
        Control? shiv = Descendants(game).OfType<Control>().FirstOrDefault(c => c.GetType().Name == "NCard" &&
            c.IsVisibleInTree() && Prop(c, "Model")?.GetType().Name == "Shiv");
        RichTextLabel? shivText = shiv?.GetNodeOrNull<RichTextLabel>("%DescriptionLabel");
        bool readablePair = false;
        if (shivText != null && shiv?.GetParent() is Control shivTip)
        {
            var sourceText = sourceCard.GetNode<RichTextLabel>("%DescriptionLabel");
            var sourceTitle = sourceCard.GetNode<Label>("%TitleLabel");
            var shivTitle = shiv.GetNode<Label>("%TitleLabel");
            Control tipSet = (Control)shivTip.GetParent().GetParent();
            var tips = tipSet.GetNode<Control>("textHoverTipContainer").GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree()).ToList();
            Control[] labels = [sourceText, sourceTitle, shivText, shivTitle];
            Rect2 canvas = tree.Root.GetVisibleRect();
            Rect2 reference = CanvasRectOf(shivTip);
            readablePair = Readable(sourceText) && Readable(shivText) && sourceTitle.Text.Length > 0 && shivTitle.Text.Length > 0 &&
                labels.All(c => c.IsVisibleInTree() && canvas.Encloses(CanvasRectOf(c))) &&
                !reference.Intersects(CanvasRectOf(sourceTitle)) && !reference.Intersects(CanvasRectOf(sourceText)) &&
                tips.All(tip => labels.All(c => !CanvasRectOf(tip).Intersects(CanvasRectOf(c))));
        }
        await Check("consequence-reference", openOnHold && openOnRelease && readablePair && DeckCards(player).Count == deck &&
            !skipped && RewardCards(selection).Contains(holder),
            $"held={openOnHold} released={openOnRelease} Shiv={shivText?.GetParsedText()} uncovered={readablePair} deck={DeckCards(player).Count}");
        await TapAsync(tree, Spot(tree, new Vector2(540, 420), new Vector2(0.15f, 0.3f)));
        await WaitFramesAsync(tree, 40);
        Control skipCard = Descendants(selection).OfType<Control>().First(c => c.GetType().Name == "NCardRewardAlternativeButton" && c.Name != PhoneChooseButton.Name);
        string cardCaption = skipCard.GetNode<Label>("Label").Text;
        await Tap(skipCard);
        Control leave = rewards.GetNode<Control>("ProceedButton");
        Label leaveLabel = leave.GetNode<Label>("%Label");
        string leaveCaption = (string)Call(new LocString("gameplay_ui", "SKIP_REWARDS_BUTTON"), "GetFormattedText")!;
        float captionWidth = leaveLabel.GetThemeFont("font").GetStringSize(leaveLabel.Text, fontSize: leaveLabel.GetThemeFontSize("font_size")).X;
        await Check("consequence-skip-card", skipped && FindScreen(tree, "NCardRewardSelectionScreen") == null &&
            FindScreen(tree, "NRewardsScreen") == rewards && DeckCards(player).Count == deck && rows.Length > 1 &&
            rows.SequenceEqual(RewardButtons(rewards).Select(b => Prop(b, "Reward"))) && leaveLabel.Text == leaveCaption &&
            leaveCaption != cardCaption && captionWidth <= leaveLabel.Size.X + 1,
            $"card={cardCaption} loot={leaveLabel.Text} width={captionWidth}/{leaveLabel.Size.X} remaining={RewardButtons(rewards).Count} deck={deck}");
        await Tap(row);
        Control reopened = FindScreen(tree, "NCardRewardSelectionScreen")!;
        var offers = RewardCards(reopened);
        Control bash = offers.Single(c => CardName(c) == "Bash");
        Control defend = offers.Single(c => CardName(c) == "DefendIronclad");
        if (offers.Any(PhoneTouchStyle.HasOutline))
            throw new InvalidOperationException("A reopened reward kept a selection outline.");
        await Tap(bash);
        await TapCoveredOfferAsync(tree, bash, defend);
        await Check("consequence-covered-offer", offers.Where(PhoneTouchStyle.HasOutline).SequenceEqual([bash]) &&
            PhoneCardRewardChoice.SelectedIndex(reopened) == offers.IndexOf(bash) && DeckCards(player).Count == deck,
            $"selected={PhoneCardRewardChoice.SelectedIndex(reopened)} deck={DeckCards(player).Count}");
        await Tap(defend);
        object[] beforeChoose = DeckCards(player).Cast<object>().ToArray();
        if (beforeChoose.Length != deck || !offers.Where(PhoneTouchStyle.HasOutline).SequenceEqual([defend]))
            throw new InvalidOperationException("The second card was not selected after reading Vulnerable.");
        await Tap(ChooseOf(reopened)!);
        var added = DeckCards(player).Cast<object>().Except(beforeChoose).ToArray();
        await Check("consequence-take-four", added.Length == 1 && added[0].GetType().Name == "DefendIronclad" &&
            DeckCards(player).Count == deck + 1 && FindScreen(tree, "NCardRewardSelectionScreen") == null &&
            Equals(Prop(player, "Gold"), gold), $"added={string.Join(",", added.Select(c => c.GetType().Name))}");
        deck++;
        await Tap(leave);
        if (FindScreen(tree, "NCombatRewardFtue") is { } reminder)
        {
            await Tap(reminder.GetNode<Control>("FtuePopup/FtueConfirmButton"));
            await Tap(leave);
        }
        await WaitFramesAsync(tree, 80);
        await Check("consequence-leave-loot", map.IsVisibleInTree() && Prop(map, "IsTravelEnabled") is true &&
            DeckCards(player).Count == deck && Equals(Prop(player, "Gold"), gold), $"travel={Prop(map, "IsTravelEnabled")} deck={deck} gold={gold}");

        Control next = Descendants(map).OfType<Control>().First(c => c.GetType().BaseType?.Name == "NMapPoint" &&
            Prop(c, "State")?.ToString() == "Travelable" && tree.Root.GetVisibleRect().HasPoint(CentreOf(c)));
        await Tap(next);
        await WaitFramesAsync(tree, 120);
        await Check("consequence-unclaimed", !map.IsVisibleInTree() && FindScreen(tree, "NRewardsScreen") == null &&
            DeckCards(player).Count == deck && Equals(Prop(player, "Gold"), gold), $"floor={Prop(run, "ActFloor")} deck={deck} gold={gold}");
        await RunConsoleCmdAsync(Sts2, "EventConsoleCmd", player, ["ABYSSAL_BATHS"]);
        await WaitFramesAsync(tree, 150);
        DismissFtues(tree, Sts2);
        await WaitFramesAsync(tree, 25);
        async Task<Control> Option(string key)
        {
            for (int i = 0; i < 12; i++)
            {
                if (OptionButtons(tree).FirstOrDefault(c => OptionRelicName(c).EndsWith(key, StringComparison.OrdinalIgnoreCase) &&
                    Prop(c, "IsEnabled") is true) is { } button) return button;
                await WaitFramesAsync(tree, 10);
            }
            string current = string.Join(", ", OptionButtons(tree).Select(c => $"{OptionRelicName(c)} {CanvasRect(c)}"));
            await Check("consequence-event-option", false, $"wanted={key} options={current} {DescribeEventText(tree)}");
            throw new InvalidOperationException($"Missing event option {key}.");
        }
        int Cost(Control button) => Convert.ToInt32(Prop(Prop(Prop(Prop(button, "Event")!, "DynamicVars")!, "Damage")!, "IntValue"));
        await Tap(await Option("IMMERSE"));
        Control linger = await Option("LINGER");
        int before = Cost(linger);
        var oldLabel = linger.GetNode<RichTextLabel>("%Text");
        await Check("consequence-repeat-price", Readable(oldLabel) && oldLabel.GetParsedText().Contains(before.ToString()), oldLabel.GetParsedText());
        point = CentreOf(linger);
        SendTouch(tree, point, pressed: true);
        await WaitMsecAsync(tree, 750);
        bool unchanged = Cost(linger) == before;
        SendTouch(tree, point, pressed: false);
        await WaitFramesAsync(tree, 90);
        linger = await Option("LINGER");
        int after = Cost(linger);
        var newLabel = linger.GetNode<RichTextLabel>("%Text");
        await Check("consequence-new-price", unchanged && after == before + 1 && Readable(newLabel) &&
            newLabel.GetParsedText().Contains(after.ToString()), newLabel.GetParsedText());
    }
}
