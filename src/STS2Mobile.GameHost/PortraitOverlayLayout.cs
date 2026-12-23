using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// Portrait layout of the in-run overlays: tutorial popups kept inside the screen, card selection previews scaled to the
/// screen width, the ancients' art centred, the Crystal Sphere minigame stacked as sphere over controls, Game Over, the
/// Dread and Blitz disclaimers and the vertical popup. Every anchored edit is
/// captured first so turning Portrait Mode off restores the desktop layout live.
/// <para>Choices sized for a finger: the Choose and Skip buttons of every choice screen at 44 points tall, the choose a
/// card screen laid out two cards to a row as the card reward is, the relic choice drawn larger, the potion popup with 44 point
/// buttons and kept inside the screen, and a 44 point touch area for the card inspect screen's upgrade tickbox and the card
/// grids' confirm button. Portrait only, and all of it is put back when Portrait Mode is turned off.</para>
/// </summary>
internal sealed class PortraitOverlayLayout
{
    public const string CrystalSphereTypeName = "MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere.NCrystalSphereScreen";
    private const string FtueNamespace = "MegaCrit.Sts2.Core.Nodes.Ftue";
    private const string MapFtueTypeName = FtueNamespace + ".NMapSelectFtue";
    private const float EdgeMargin = 16f;
    private const float PreviewMargin = 40f;

    public const string GameOverTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen";
    private const float QuoteMargin = 60f;

    public const string DreadDisclaimerTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Dread.NDreadInfoDisclaimer";
    public const string BlitzDisclaimerTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.Blitz.NBlitzInfoDisclaimer";

    public const string VerticalPopupTypeName = "MegaCrit.Sts2.Core.Nodes.CommonUi.NVerticalPopup";
    private const float PopupMaxScale = 1.8f;
    private const float PopupMargin = 40f;

    private const float GameOverButtonWidth = 560f;
    private const float GameOverButtonHeight = 128f;
    private const float GameOverButtonBottom = 112f;
    private const int GameOverButtonFont = 56;
    private const float GameOverSummaryMargin = 48f;
    private const float GameOverSummaryMaxScale = 1.7f;
    private const float GameOverSummaryGap = 24f;
    private const float GameOverQuoteScale = 1.35f;
    private const float VictoryMargin = 28f;

    public static readonly HashSet<string> WatchedTypeNames = new(StringComparer.Ordinal)
    {
        CrystalSphereTypeName, GameOverTypeName, DreadDisclaimerTypeName, BlitzDisclaimerTypeName, VerticalPopupTypeName,
    };

    /// <summary>The game over buttons' own state, put back in landscape: where the game shows each, its size, pivot and font limit.</summary>
    private sealed record GameOverButton(Vector2 ShowOffset, Vector2 Size, Vector2 Pivot, int MaxFont, float LabelLeft, float LabelRight);
    private readonly Dictionary<ulong, GameOverButton> _gameOverButtons = new();
    private readonly Dictionary<ulong, TextServer.AutowrapMode> _wrapModes = new();

    private readonly Dictionary<ulong, PortraitControlSnapshot> _snapshots = new();
    private readonly HashSet<ulong> _logged = new();

    public void ApplyNode(Control control, string typeName, float capHeight, Vector2 canvas)
    {
        if (typeName == CrystalSphereTypeName) LayoutCrystalSphere(control, capHeight, canvas);
        else if (typeName == GameOverTypeName) LayoutGameOver(control, canvas);
        else if (typeName is DreadDisclaimerTypeName or BlitzDisclaimerTypeName) LayoutModeRules(control, c => Capture(c));
        else if (typeName == VerticalPopupTypeName) LayoutVerticalPopup(control, canvas);
    }

    /// <summary>
    /// The game's shared yes/no popup (abandoning a run, from the main menu or the pause menu, and the multiplayer, mod and error
    /// popups) is 522 x 600 units with 180 x 72 unit Yes and No buttons: 25 points tall on the phone. In portrait it is
    /// drawn larger about its centre, up to 1.8 (the buttons 45 points, its text about 16), as far as the screen allows. The
    /// popups that hold it animate only their own position, so the scale holds.
    /// </summary>
    private void LayoutVerticalPopup(Control popup, Vector2 canvas)
    {
        PortraitControlSnapshot snap = Capture(popup);
        float width = snap.InitialOffsetRight - snap.InitialOffsetLeft;
        float height = snap.InitialOffsetBottom - snap.InitialOffsetTop;
        if (width <= 1f || height <= 1f) return;
        float parentScale = popup.GetParent() is Control p && p.IsInsideTree() ? Math.Max(p.GetGlobalTransformWithCanvas().Scale.X, 0.01f) : 1f;
        float onScreen = Math.Min(PopupMaxScale, Math.Min((canvas.X - 2f * PopupMargin) / width, (canvas.Y - 2f * PopupMargin) / height));
        float scale = onScreen / parentScale;
        popup.PivotOffset = new Vector2(width, height) / 2f;
        popup.Scale = new Vector2(scale, scale);
        if (_logged.Add(popup.GetInstanceId()))
            GD.Print($"Portrait overlay: {popup.GetParent()?.Name}/{popup.Name} drawn at {onScreen:F2}.");
    }

    internal static void LayoutModeRules(Control disclaimer, Action<Control> capture, LandscapeSafeBounds? landscape = null)
    {
        if (disclaimer.GetNodeOrNull<Control>("Image") is not { } image) return;
        const float listHeight = 640f;
        const float gap = 16f;
        bool stacked = landscape == null && image.HasNode("LeftList");
        float extra = stacked ? listHeight + gap : 0f;
        Rect2 area = landscape is { } safe
            ? new Rect2(safe.Left, safe.Top, safe.Width, safe.Height)
            : PortraitMenuLayout.ModeArea(disclaimer, new Rect2(Vector2.Zero, disclaimer.Size));
        if (area.Size.X < 100f || area.Size.Y < 100f) return;
        float scale = Math.Min((area.Size.X - 48f) / image.Size.X, (area.Size.Y - 40f) / (image.Size.Y + extra));
        capture(image);
        // The opening tween owns Position.Y. Scale about a pivot that centres the image and both columns together.
        Vector2 shift = area.GetCenter() - disclaimer.Size * 0.5f - Vector2.Down * (extra * scale * 0.5f);
        image.PivotOffset = image.Size * 0.5f + (Mathf.IsEqualApprox(scale, 1f) ? Vector2.Zero : shift / (1f - scale));
        image.Scale = Vector2.One * scale;
        if (image.GetNodeOrNull<Control>("ConfirmButton") is { } confirm)
        {
            capture(confirm);
            float height = MathF.Ceiling(PortraitBands.MinTarget / image.GetGlobalTransformWithCanvas().Scale.Y);
            confirm.OffsetTop = -101f - height * 0.5f;
            confirm.OffsetBottom = -101f + height * 0.5f;
            confirm.PivotOffset = confirm.Size * 0.5f;
        }
        if (image.GetNodeOrNull<Control>("LeftList") is not { } left ||
            image.GetNodeOrNull<Control>("RightList") is not { } right) return;
        float listScale = stacked ? 1f : 1.35f / scale;
        float innerEdge = stacked ? gap * 0.5f : image.Size.X * 0.5f - 28f;
        float width = ((area.Size.X * 0.5f - 24f) / scale - innerEdge) / listScale;
        float top = stacked ? image.Size.Y * 0.5f + gap : -listHeight * listScale * 0.5f;
        PlaceList(left, -innerEdge - width * listScale);
        PlaceList(right, innerEdge);

        void PlaceList(Control list, float x)
        {
            capture(list);
            list.CustomMinimumSize = Vector2.Zero;
            list.Scale = Vector2.One * listScale;
            list.OffsetLeft = x;
            list.OffsetRight = x + width;
            list.OffsetTop = top;
            list.OffsetBottom = top + listHeight;
        }
    }

    /// <summary>
    /// The death quote is one unwrapped line centred on the banner, as wide as its text, at about 8 points: a long quote runs
    /// off both sides of the portrait screen. It is drawn larger and wraps inside the screen width instead.
    /// </summary>
    private void LayoutGameOver(Control screen, Vector2 canvas)
    {
        LayoutGameOverButtons(screen);
        _gameOvers.Add(screen.GetInstanceId());
        if (screen.FindChild("DeathQuoteLabel", recursive: true, owned: false) is RichTextLabel quote)
        {
            Capture(quote);
            _wrapModes.TryAdd(quote.GetInstanceId(), quote.AutowrapMode);
            float parentScale = quote.GetParent() is Control p ? Math.Max(p.GetGlobalTransformWithCanvas().Scale.X, 0.01f) : 1f;
            float half = (canvas.X / 2f - QuoteMargin) / (parentScale * GameOverQuoteScale);
            quote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            quote.OffsetLeft = -half;
            quote.OffsetRight = half;
            quote.PivotOffset = new Vector2(half, 0f);
            quote.Scale = new Vector2(GameOverQuoteScale, GameOverQuoteScale);
            if (_logged.Add(screen.GetInstanceId())) GD.Print($"Portrait overlay: game over quote wraps at {2f * half:F0}.");
        }
        if (screen.GetNodeOrNull<RichTextLabel>("%VictoryDamageLabel") is { } damage)
        {
            Capture(damage);
            damage.PivotOffset = Vector2.Zero;
            damage.Scale = Vector2.One * GameOverQuoteScale;
            damage.Position = new Vector2(VictoryMargin, canvas.Y * 0.62f);
            damage.Size = new Vector2(canvas.X - 2f * VictoryMargin, canvas.Y * 0.2f) / GameOverQuoteScale;
        }
        FitGameOverSummary(screen, canvas);
    }

    /// <summary>
    /// The three actions share one spot. The game animates to a cached position and uses scale for hover.
    /// View Run is disabled and parked just below the canvas. Enlarging it would put it over Continue.
    /// </summary>
    private void LayoutGameOverButtons(Control screen)
    {
        foreach (string name in new[] { "ContinueButton", "LeaderboardButton", "MainMenuButton" })
        {
            if (screen.GetNodeOrNull<Control>("%" + name) is not { } button || button.GetParent() is not Control parent) continue;
            if (button.GetType().GetField("_showPosition", InstAll) is not { } field || field.GetValue(button) is not Vector2 show) continue;
            ulong id = button.GetInstanceId();
            Control? label = button.GetNodeOrNull<Control>("Label");
            if (!_gameOverButtons.ContainsKey(id))
            {
                int maxFont = label?.GetType().GetProperty("MaxFontSize", InstAll)?.GetValue(label) is int max ? max : 0;
                Vector2 offset = show - parent.Size * new Vector2(button.AnchorLeft, button.AnchorTop);
                _gameOverButtons[id] = new GameOverButton(offset, button.Size, button.PivotOffset, maxFont, label?.OffsetLeft ?? 0f, label?.OffsetRight ?? 0f);
            }
            var size = new Vector2(GameOverButtonWidth, GameOverButtonHeight);
            var target = new Vector2((parent.Size.X - size.X) / 2f, parent.Size.Y - GameOverButtonBottom - size.Y);
            if (show == target && button.Size == size) continue;
            // Hidden buttons sit below or beside their show position: keep that offset.
            Vector2 away = button.Position - show;
            field.SetValue(button, target);
            button.Size = size;
            button.Position = target + away;
            button.PivotOffset = size / 2f;
            GameOverButton state = _gameOverButtons[id];
            if (label != null) SetButtonLabel(label, state.MaxFont > 0 ? GameOverButtonFont : 0, state.LabelLeft, state.LabelRight);
            if (_logged.Add(id)) GD.Print($"Portrait overlay: game over {name} is {size.X:F0}x{size.Y:F0} at {target.X:F0},{target.Y:F0}.");
        }
    }

    /// <summary>
    /// The run summary (score lines, badges, unlock progress and discoveries) keeps its desktop size, about two thirds of the
    /// portrait width with 8 point text, centred just under the death quote. It moves into the band between the quote and the
    /// buttons and grows to the screen width or that band's height. Its container resets the summary's own scale whenever it
    /// sorts, so the centring container around it is moved and scaled instead, and every frame, because the summary's size
    /// changes as its lines and discoveries appear.
    /// </summary>
    private void FitGameOverSummary(Control screen, Vector2 canvas) =>
        FitGameOverSummary(screen, canvas.X - 2f * GameOverSummaryMargin,
            canvas.Y - GameOverButtonBottom - GameOverButtonHeight - GameOverSummaryMargin,
            GameOverSummaryMaxScale, GameOverSummaryGap, _gameOverCentreY, c => Capture(c));

    /// <summary>
    /// Moves the run summary into the band from under the death quote (<paramref name="quoteGap"/> below it) to
    /// <paramref name="bandBottom"/>, scaled up to <paramref name="maxScale"/> within <paramref name="maxWidth"/> and that band.
    /// </summary>
    internal static void FitGameOverSummary(Control screen, float maxWidth, float bandBottom, float maxScale, float quoteGap,
        Dictionary<ulong, float> centreYs, Action<Control> capture)
    {
        // The summary's own box has 250-unit side margins; its content box is what is drawn.
        if (screen.GetNodeOrNull<Control>("%RunSummaryContainer") is not { } summary || summary.GetNodeOrNull<Control>("Container") is not { } content ||
            content.Size.X < 2f || content.Size.Y < 2f || summary.GetParent() is not Control centre || centre.GetParent() is not Control outer) return;
        capture(centre);
        ulong id = centre.GetInstanceId();
        if (!centreYs.TryGetValue(id, out float gameY)) centreYs[id] = gameY = centre.Position.Y;
        float outerScale = Math.Max(outer.GetGlobalTransformWithCanvas().Scale.X, 0.01f);
        float outerTop = outer.GetGlobalTransformWithCanvas().Origin.Y;
        Vector2 contentCentre = summary.Position + content.Position + content.Size / 2f;
        float width = content.Size.X * outerScale;
        float height = content.Size.Y * outerScale;
        float gameCentreY = outerTop + (gameY + contentCentre.Y) * outerScale;
        float bandTop = gameCentreY - height / 2f;
        if (screen.FindChild("DeathQuoteLabel", recursive: true, owned: false) is RichTextLabel { } quote && quote.IsVisibleInTree())
            bandTop = Math.Max(bandTop, quote.GetGlobalRect().Position.Y + quote.GetContentHeight() * quote.GetGlobalTransformWithCanvas().Scale.Y + quoteGap);
        float scale = Math.Min(maxScale, maxWidth / width);
        if (bandBottom > bandTop) scale = Math.Min(scale, (bandBottom - bandTop) / height);
        scale = Math.Max(scale, 1f);
        float centreY = bandTop + height * scale / 2f;
        Vector2 position = new(centre.Position.X, gameY + (centreY - gameCentreY) / outerScale);
        Vector2 pivot = contentCentre;
        if (centre.Position.DistanceSquaredTo(position) > 0.25f) centre.Position = position;
        if (centre.PivotOffset != pivot) centre.PivotOffset = pivot;
        if (Math.Abs(centre.Scale.X - scale) > 0.001f) centre.Scale = new Vector2(scale, scale);
    }

    private void RestoreGameOverButtons()
    {
        foreach ((ulong id, GameOverButton state) in _gameOverButtons)
        {
            if (GodotObject.InstanceFromId(id) is not Control button || !GodotObject.IsInstanceValid(button) || button.GetParent() is not Control parent) continue;
            if (button.GetType().GetField("_showPosition", InstAll) is not { } field || field.GetValue(button) is not Vector2 show) continue;
            Vector2 away = button.Position - show;
            Vector2 target = state.ShowOffset + parent.Size * new Vector2(button.AnchorLeft, button.AnchorTop);
            field.SetValue(button, target);
            button.Size = state.Size;
            button.Position = target + away;
            button.PivotOffset = state.Pivot;
            if (button.GetNodeOrNull<Control>("Label") is { } label) SetButtonLabel(label, state.MaxFont, state.LabelLeft, state.LabelRight);
        }
        _gameOverButtons.Clear();
    }

    private readonly HashSet<ulong> _ftues = new();
    private readonly PhoneFtueLayout _phoneFtues = new();
    private readonly HashSet<ulong> _previewRows = new();
    private readonly HashSet<ulong> _ancientBgs = new();
    private readonly HashSet<ulong> _peekButtons = new();
    private readonly HashSet<ulong> _gameOvers = new();
    private ulong _victoryScreen;
    private readonly Dictionary<ulong, float> _gameOverCentreY = new();
    private const string PeekButtonTypeName = "MegaCrit.Sts2.Core.Nodes.Combat.NPeekButton";
    private const string CardSelectionNamespace = "MegaCrit.Sts2.Core.Nodes.Screens.CardSelection";
    private const float PeekSideMargin = 32f;
    private const float PeekBottomMargin = 150f;
    private const string AncientBgTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NAncientBgContainer";
    private const float AncientArtWidth = 1920f;

    /// <summary>Called for every node the tree adds: tutorial popups and card preview rows are followed from then on.</summary>
    public void Track(Node node)
    {
        if (node is not Control control) return;
        _phoneFtues.Track(control);
        Type type = control.GetType();
        if (type.FullName == GameOverTypeName && control.GetNodeOrNull<RichTextLabel>("%VictoryDamageLabel") is { } damage)
        {
            // Defeat leaves the scene's placeholder in this label.
            string placeholder = damage.Text;
            control.Ready += () =>
            {
                if (damage.Text != placeholder) _victoryScreen = control.GetInstanceId();
            };
        }
        else if (type.Namespace == FtueNamespace && type.FullName != MapFtueTypeName && IsFtueRoot(type))
            _ftues.Add(control.GetInstanceId());
        else if (type.FullName == AncientBgTypeName)
            _ancientBgs.Add(control.GetInstanceId());
        else if (type.FullName == PeekButtonTypeName)
            _peekButtons.Add(control.GetInstanceId());
        else if (control.Name == "Cards" && control.GetParent() is Control parent && parent.Name.ToString().Contains("PreviewContainer", StringComparison.Ordinal))
            _previewRows.Add(control.GetInstanceId());
        else
            TrackChoice(control, type.FullName);
    }

    private static bool IsFtueRoot(Type type)
    {
        for (Type? t = type; t != null; t = t.BaseType)
            if (t.Name == "NFtue") return true;
        return false;
    }

    /// <summary>Per frame: popups and previews are placed by the game as they open, so they are kept in each frame.</summary>
    public void OnProcessFrame(Window root, float relicBandHeight = PortraitBands.RelicBandHeight)
    {
        Vector2 canvas = root.GetVisibleRect().Size;
        foreach (ulong id in _ftues)
            if (GodotObject.InstanceFromId(id) is Control ftue && GodotObject.IsInstanceValid(ftue) && ftue.IsVisibleInTree())
                KeepFtueOnScreen(ftue, canvas);
        foreach (ulong id in _previewRows)
            if (GodotObject.InstanceFromId(id) is Control row && GodotObject.IsInstanceValid(row) && row.IsVisibleInTree())
                FitPreviewRow(row, canvas);
        foreach (ulong id in _ancientBgs)
            if (GodotObject.InstanceFromId(id) is Control bg && GodotObject.IsInstanceValid(bg) && bg.IsVisibleInTree())
                CentreAncientArt(bg, canvas);
        foreach (ulong id in _peekButtons)
            if (GodotObject.InstanceFromId(id) is Control peek && GodotObject.IsInstanceValid(peek) && peek.IsInsideTree())
                PlacePeekButton(peek, canvas);
        foreach (ulong id in _gameOvers)
            if (GodotObject.InstanceFromId(id) is Control gameOver && GodotObject.IsInstanceValid(gameOver) && gameOver.IsVisibleInTree())
            {
                if (id == _victoryScreen && gameOver.GetNodeOrNull<Control>("%CreatureContainer") is { } figures &&
                    figures.GetChildCount() > 0 && figures.GetChild(0) is Node2D player)
                {
                    Capture(figures);
                    figures.Position = new Vector2(0f, canvas.Y * 0.6f - player.Position.Y);
                }
                FitGameOverSummary(gameOver, canvas);
            }
        UpdateChoices(canvas, relicBandHeight);
    }

    /// <summary>
    /// Every card choice screen shown in a fight has a peek button (to look at the fight behind it) at the left middle, which in
    /// portrait sits on the first card: a touch there would hit the button and the card would not pick. In portrait it moves to
    /// the bottom left corner, under the cards' row and beside the screen's own prompt. The hand's select mode keeps its own,
    /// which is over the player, not over cards.
    /// </summary>
    private void PlacePeekButton(Control peek, Vector2 canvas)
    {
        if (peek.GetParent()?.GetType().Namespace != CardSelectionNamespace) return;
        Capture(peek);
        float size = peek.OffsetRight - peek.OffsetLeft;
        if (size < 1f) size = 128f;
        float safeBottom = PortraitBetweenLayout.SafeCanvasBottom(peek, canvas.Y);
        float bottomMargin = peek.GetParent().GetNodeOrNull<Control>("ViewUpgrades") is { Visible: true }
            ? PortraitBetweenMath.ComputePortraitGridFooter(canvas.X, canvas.Y, safeBottom, true, true, false, false).ViewUpgradesBottomMargin
            : PhoneActionPlacement.BottomSafeLimit(canvas.Y, safeBottom, extraMargin: 36f, minFloor: PeekBottomMargin);
        if (peek.AnchorTop == 1f && Math.Abs(peek.OffsetBottom + bottomMargin) < 0.5f) return;
        peek.AnchorLeft = peek.AnchorRight = 0f;
        peek.AnchorTop = peek.AnchorBottom = 1f;
        peek.OffsetLeft = PeekSideMargin;
        peek.OffsetRight = PeekSideMargin + size;
        peek.OffsetBottom = -bottomMargin;
        peek.OffsetTop = -bottomMargin - size;
        if (_logged.Add(peek.GetInstanceId())) GD.Print($"Portrait overlay: peek button of {peek.GetParent()!.GetType().Name} moved to the bottom left.");
    }

    /// <summary>
    /// The ancient's art is 1920 wide; the game places it for the narrowest desktop shape (4:3) at x -140, which on the portrait
    /// screen shows its left part. Centre it instead; the game's own placement comes back when the window changes again.
    /// </summary>
    private static void CentreAncientArt(Control bg, Vector2 canvas)
    {
        float x = -(AncientArtWidth - canvas.X) / 2f;
        if (Math.Abs(bg.Position.X - x) > 0.5f) bg.Position = new Vector2(x, bg.Position.Y);
    }

    private void KeepFtueOnScreen(Control ftue, Vector2 canvas)
    {
        float top = PortraitLayout.ComputeCapHeight(ftue.GetWindow());
        float bottom = PortraitBetweenLayout.SafeCanvasBottom(ftue, canvas.Y);
        if (_phoneFtues.TryPlace(ftue, new Rect2(0f, top, canvas.X, bottom - top), Capture)) return;
        foreach (Control popup in ftue.GetChildren().OfType<Control>())
        {
            if (!popup.Visible || popup.Name == "Arrow") continue;
            Rect2 rect = popup.GetGlobalRect();
            if (rect.Size.X >= canvas.X * 0.95f && rect.Size.Y >= canvas.Y * 0.95f) continue;
            float dx = 0f, dy = 0f;
            if (rect.End.X > canvas.X - EdgeMargin) dx = canvas.X - EdgeMargin - rect.End.X;
            if (rect.Position.X + dx < EdgeMargin) dx = EdgeMargin - rect.Position.X;
            if (rect.End.Y > canvas.Y - EdgeMargin) dy = canvas.Y - EdgeMargin - rect.End.Y;
            if (rect.Position.Y + dy < EdgeMargin) dy = EdgeMargin - rect.Position.Y;
            if (Math.Abs(dx) < 0.5f && Math.Abs(dy) < 0.5f) continue;
            Vector2 parentScale = popup.GetParent() is Control p ? p.GetGlobalTransformWithCanvas().Scale : Vector2.One;
            popup.Position += new Vector2(dx / Math.Max(parentScale.X, 0.01f), dy / Math.Max(parentScale.Y, 0.01f));
            if (_logged.Add(popup.GetInstanceId()))
                GD.Print($"Portrait overlay: kept {ftue.GetType().Name}/{popup.Name} on screen (moved {dx:F0},{dy:F0}).");
        }
    }

    /// <summary>
    /// The game scales its preview row by card count (1, 0.8, 0.55) for a 1920-wide screen; three or more cards run off the
    /// portrait screen, so the row's scale is capped at what fits. The game sets its pivot to the row's centre.
    /// </summary>
    private static void FitPreviewRow(Control row, Vector2 canvas)
    {
        if (row.Size.X <= 1f) return;
        float fit = (canvas.X - 2f * PreviewMargin) / row.Size.X;
        if (row.Scale.X > fit + 0.001f) row.Scale = new Vector2(fit, fit);
    }

    private const float SphereRadius = 430f;
    private (ulong Box, float X, float Y, Vector2 Scale)? _sphereDialogue;

    private void LayoutCrystalSphere(Control screen, float capHeight, Vector2 canvas)
    {
        // The event stays open beneath the sphere, whose art only covers the top of a tall screen.
        if (screen.GetNodeOrNull<ColorRect>("EventCover") is not { } cover)
        {
            cover = new ColorRect { Name = "EventCover", Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
            screen.AddChild(cover);
            screen.MoveChild(cover, 0);
            cover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        Capture(cover).RecordInitialVisibility(false);
        cover.Visible = true;

        // The sphere sits left of centre in 2560 x 1200 art (x 1086, y 674 of the art, scaled 1.04 about 1280, 600). Bring it
        // to the middle of the screen under the top bar, and the controls under it.
        float sphereY = capHeight + PortraitBands.TopBarHeight + 24f + SphereRadius;
        if (screen.GetNodeOrNull<Control>("Bg") is { } bg)
        {
            PortraitControlSnapshot snap = Capture(bg);
            float centreX = canvas.X / 2f, centreY = canvas.Y / 2f;
            float sphereNowX = centreX + (1086.5f - 1280f) * 1.04f;
            float sphereNowY = centreY - 588f + 600f + (674f - 600f) * 1.04f;
            float dx = centreX - sphereNowX, dy = sphereY - sphereNowY;
            bg.OffsetLeft = snap.InitialOffsetLeft + dx;
            bg.OffsetRight = snap.InitialOffsetRight + dx;
            bg.OffsetTop = snap.InitialOffsetTop + dy;
            bg.OffsetBottom = snap.InitialOffsetBottom + dy;
        }
        if (screen.GetNodeOrNull<Control>("Ui") is not { } ui) return;
        Capture(ui);
        ui.CustomMinimumSize = Vector2.Zero;
        ui.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        float counterY = sphereY + SphereRadius + 16f;
        const float margin = 24f;
        if (ui.GetNodeOrNull<Control>("DivinationsLeft") is { } counter)
        {
            Capture(counter);
            counter.AnchorTop = counter.AnchorBottom = 0f;
            counter.OffsetLeft = 80f;
            counter.OffsetRight = canvas.X - margin;
            counter.OffsetTop = counterY;
            counter.OffsetBottom = counterY + 52f;
        }
        float controlsY = counterY + 68f;
        if (ui.GetNodeOrNull<Control>("RightUi") is { } rightUi)
        {
            Capture(rightUi);
            float room = PortraitBetweenLayout.SafeCanvasBottom(screen, canvas.Y) - controlsY - 12f;
            float scale = Math.Clamp(room / 650f, 0.9f, 1.35f);
            rightUi.Scale = Vector2.One * scale;
            rightUi.AnchorLeft = rightUi.AnchorRight = 0f;
            rightUi.AnchorTop = rightUi.AnchorBottom = 0f;
            rightUi.OffsetLeft = margin;
            rightUi.OffsetRight = margin + (canvas.X - 2f * margin) / scale;
            rightUi.OffsetTop = controlsY;
            rightUi.OffsetBottom = controlsY + room / scale;
            foreach (string name in new[] { "BigDivinationButton", "SmallDivinationButton" })
            {
                if (rightUi.GetNodeOrNull<Control>(name) is not { } button) continue;
                Capture(button);
                button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            }
            if (rightUi.GetNodeOrNull<Control>("Instructions/VBoxContainer") is { } copy)
            {
                Capture(copy);
                copy.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                copy.OffsetLeft = 28f;
                copy.OffsetRight = -28f;
                copy.OffsetTop = 12f;
                copy.OffsetBottom = -12f;
                copy.AddThemeConstantOverride("separation", 10);
                if (copy.GetNodeOrNull<RichTextLabel>("InstructionsDescription") is { } body)
                {
                    Capture(body);
                    body.CustomMinimumSize = Vector2.Zero;
                    body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
                    float points = (float)SafeAreaCanvas.ShortEdgePoints();
                    float size = points >= LandscapeLayoutMath.DesktopShortEdgePoints
                        ? Math.Max(24f, LandscapeLayoutMath.MinReadableFontPoints * canvas.X / (points * scale))
                        : 32f / scale;
                    PortraitSubmenuLayout.SetRichTextSize(body, (int)MathF.Ceiling(size));
                }
            }
        }
        if (screen.GetNodeOrNull<Node2D>("Dialogue") is { } dialogue && dialogue.GetNodeOrNull<Node2D>("DialogueBox") is { } bubble)
        {
            // Each line randomises Dialogue's X from 1100 to 1200 and animates the bubble's Y.
            if (_sphereDialogue?.Box != bubble.GetInstanceId())
                _sphereDialogue = (bubble.GetInstanceId(), bubble.Position.X, dialogue.Position.Y, bubble.Scale);
            bubble.Scale = _sphereDialogue.Value.Scale * (4f / 3f);
            bubble.Position = new Vector2(canvas.X - 1200f - 164f, bubble.Position.Y);
            dialogue.Position = new Vector2(dialogue.Position.X, controlsY + 160f);
        }
        if (_logged.Add(screen.GetInstanceId())) GD.Print($"Portrait overlay: crystal sphere laid out (sphere centre y {sphereY:F0}).");
    }

    private const string AlternativeButtonTypeName = CardSelectionNamespace + ".NCardRewardAlternativeButton";
    private const string SkipButtonTypeName = CardSelectionNamespace + ".NChoiceSelectionSkipButton";
    internal const string ChooseCardTypeName = CardSelectionNamespace + ".NChooseACardSelectionScreen";
    internal const string ChooseBundleTypeName = CardSelectionNamespace + ".NChooseABundleSelectionScreen";
    private const string ChooseRelicTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NChooseARelicSelection";
    private const string PotionPopupTypeName = "MegaCrit.Sts2.Core.Nodes.Potions.NPotionPopup";
    private const string UpgradeTickboxTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens.NUpgradePreviewTickbox";
    private const string InspectCardScreenTypeName = "MegaCrit.Sts2.Core.Nodes.Screens.NInspectCardScreen";
    private const string ConfirmButtonTypeName = "MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton";
    private const BindingFlags InstAll = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // The Choose and Skip buttons: 276 x 73 in the game, 44 points tall here with the picture kept in proportion where the row
    // has room (two side by side just fit the screen), and the text grown with it up to this much.
    private static readonly Vector2 ChoiceButtonBaseSize = new(276f, 73f);
    private const float ChoiceSideMargin = 56f;
    private const float ChoiceMaxFontGrowth = 1.5f;

    // Choose a card: the card reward's own portrait numbers (PortraitBetweenLayout), so both screens read alike.
    private const float ChoiceCardWidth = 300f;
    private const float ChoiceCardHeight = 422f;
    private const float ChoiceHolderScale = 0.8f;
    private const float ChoiceBannerBottom = 172f;
    private const float ChoiceCardRowSpacing = 340f;
    private const float BundleWidth = 400f;
    private const float BundleHeight = 560f;
    // CardBundle Hitbox spans y=-307..+253 around origin (visual centre at -27).
    private const float BundleOriginOffsetY = 27f;
    private const float PeekSize = 128f;

    // The relic choice: 68 unit holders drawn at twice their size about their middle, 200 units apart.
    private const float RelicHolderSize = 68f;
    private const float RelicHolderScale = 2f;
    private const float RelicSpacing = 200f;
    private const float RelicMaxRowScale = 1.6f;
    private const float RelicTipRoom = 230f;

    private const float PotionPopupGap = 12f;
    private const float PotionPopupMaxScale = 1.6f;
    private const float InspectTickboxRaise = 10f;

    private sealed class ChoiceButton(PortraitControlSnapshot snapshot, Vector2 minSize, Vector2 pivot)
    {
        public readonly PortraitControlSnapshot Snapshot = snapshot;
        public readonly Vector2 MinSize = minSize;
        public readonly Vector2 Pivot = pivot;
        public float LabelLeft, LabelRight;
        public int LabelMaxFont;
        public Vector2 Applied;

        public Vector2 BaseSize => MinSize is { X: > 1f, Y: > 1f } ? MinSize : ChoiceButtonBaseSize;
    }

    private readonly HashSet<ulong> _choiceButtonIds = new();
    private readonly Dictionary<ulong, ChoiceButton> _choiceButtons = new();
    private readonly HashSet<ulong> _chooseCardScreens = new();
    private readonly HashSet<ulong> _chooseBundleScreens = new();
    private readonly HashSet<ulong> _chooseRelicScreens = new();
    private readonly Dictionary<ulong, (Vector2 Centre, float Width)> _buttonRows = new();
    private readonly Dictionary<ulong, List<ulong>> _cardOrders = new();
    private readonly Dictionary<ulong, List<ulong>> _bundleOrders = new();
    private readonly Dictionary<ulong, Vector2> _bundleOriginalPositions = new();
    private readonly Dictionary<ulong, bool> _besidePeek = new();
    private readonly HashSet<ulong> _choiceSnapshots = new();
    private readonly HashSet<ulong> _potionPopups = new();
    private readonly Dictionary<ulong, (Vector2 Position, Vector2 Scale)> _fittedPopups = new();
    private Shader? _potionPointer;
    private readonly HashSet<ulong> _inspectTickboxes = new();
    private readonly HashSet<ulong> _viewUpgrades = new();
    private readonly HashSet<ulong> _liftedChoiceBanners = new();
    private readonly HashSet<ulong> _selectionConfirms = new();
    private readonly Dictionary<ulong, float> _confirmPads = new();
    private bool _choicesFailed;

    internal static PortraitOverlayLayout? Instance { get; private set; }

    public PortraitOverlayLayout() => Instance = this;

    /// <summary>
    /// Where the Choose and Skip buttons of a choice screen go in portrait: the middle of their row, measured from the middle of
    /// the screen (the buttons are anchored there), and the row's width. Null in landscape and for screens that keep the game's
    /// own place (<see cref="PhoneChoiceConfirm"/> then uses where the game put Skip).
    /// </summary>
    internal static (Vector2 Centre, float Width)? ChoiceButtonRow(Control screen)
    {
        if (Instance is not { _choicesFailed: false } layout || !SafeAreaCanvas.IsPortrait) return null;
        ulong id = screen.GetInstanceId();
        if (!layout._buttonRows.ContainsKey(id))
        {
            // Asked before this pass has seen the screen (it is only now entering the tree): lay it out at once.
            try
            {
                layout.LayoutChoiceScreen(screen, CanvasOf(screen));
            }
            catch (Exception error)
            {
                layout.FailChoices(error);
                return null;
            }
        }
        return layout._buttonRows.TryGetValue(id, out (Vector2 Centre, float Width) row) ? row : null;
    }

    /// <summary>
    /// Gives a Choose or Skip button its portrait size now, before the game's <c>_Ready</c> reads where it stands, and returns
    /// that size; null in landscape.
    /// </summary>
    internal static Vector2? GrowChoiceButtonNow(Control button)
    {
        if (Instance is not { _choicesFailed: false } layout || !SafeAreaCanvas.IsPortrait) return null;
        try
        {
            return layout.GrowChoiceButton(button, CanvasOf(button));
        }
        catch (Exception error)
        {
            layout.FailChoices(error);
            return null;
        }
    }

    private void TrackChoice(Control control, string? typeName)
    {
        ulong id = control.GetInstanceId();
        switch (typeName)
        {
            case AlternativeButtonTypeName or SkipButtonTypeName:
                _choiceButtonIds.Add(id);
                break;
            case ChooseCardTypeName:
                _chooseCardScreens.Add(id);
                break;
            case ChooseBundleTypeName:
                _chooseBundleScreens.Add(id);
                break;
            case ChooseRelicTypeName:
                _chooseRelicScreens.Add(id);
                break;
            case PotionPopupTypeName:
                _potionPopups.Add(id);
                return;
            case UpgradeTickboxTypeName:
            case "MegaCrit.Sts2.Core.Nodes.CommonUi.NTickbox" when control.Name == "Upgrades":
                if (control.GetParent()?.GetType().FullName == InspectCardScreenTypeName) _inspectTickboxes.Add(id);
                else if (ViewUpgradesBox(control) is { } box) _viewUpgrades.Add(box.GetInstanceId());
                return;
            case ConfirmButtonTypeName:
                if (control.Name == "SelectModeConfirmButton" ||
                    control.GetParent() is { } holder && (holder.GetType().Namespace == CardSelectionNamespace ||
                        holder.GetParent()?.GetType().Namespace == CardSelectionNamespace))
                    _selectionConfirms.Add(id);
                return;
            default:
                return;
        }
        // A choice screen and its buttons take their portrait places as they enter the tree, before the game's _Ready: the Skip
        // button slides in to where it stands then, so it must already stand in its portrait place.
        if (_choicesFailed || !SafeAreaCanvas.IsPortrait) return;
        try
        {
            Vector2 canvas = CanvasOf(control);
            if (typeName is ChooseCardTypeName or ChooseBundleTypeName or ChooseRelicTypeName) LayoutChoiceScreen(control, canvas);
            else GrowChoiceButton(control, canvas);
        }
        catch (Exception error)
        {
            FailChoices(error);
        }
    }

    private void UpdateChoices(Vector2 canvas, float relicBandHeight)
    {
        if (_choicesFailed) return;
        try
        {
            foreach (ulong id in _chooseCardScreens)
                if (Live(id) is { } screen) LayoutChooseCard(screen, canvas, relicBandHeight);
            foreach (ulong id in _chooseBundleScreens)
                if (Live(id) is { } screen) LayoutChooseBundle(screen, canvas, relicBandHeight);
            foreach (ulong id in _chooseRelicScreens)
                if (Live(id) is { } screen) LayoutChooseRelic(screen, canvas);
            foreach (ulong id in _choiceButtonIds)
                if (Live(id) is { } button) GrowChoiceButton(button, canvas);
            foreach (ulong id in _potionPopups)
                if (Live(id) is { } popup) FitPotionPopup(popup, canvas);
            foreach (ulong id in _inspectTickboxes)
                if (Live(id) is { } tickbox) GrowInspectTickbox(tickbox);
            foreach (ulong id in _viewUpgrades)
                if (Live(id) is { } box) GrowViewUpgrades(box, canvas);
            foreach (ulong id in _selectionConfirms)
                if (Live(id) is { } confirm) GrowSelectionConfirm(confirm);
        }
        catch (Exception error)
        {
            FailChoices(error);
        }
    }

    /// <summary>A failure leaves the choices as the game lays them out: small, but all of them working.</summary>
    private void FailChoices(Exception error)
    {
        if (_choicesFailed) return;
        _choicesFailed = true;
        GD.PrintErr("Portrait overlay: the larger choices were turned off after an error: ", error);
        try
        {
            RestoreChoices();
        }
        catch (Exception again)
        {
            GD.PrintErr("Portrait overlay: the choices could not be put back: ", again.Message);
        }
    }

    private static Control? Live(ulong id) =>
        GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control) && control.IsInsideTree() &&
        !control.IsQueuedForDeletion() ? control : null;

    /// <summary>The canvas a node is drawn on; a node that is still entering the tree is asked through its parent.</summary>
    private static Vector2 CanvasOf(Node node)
    {
        Node? inTree = node;
        while (inTree != null && !inTree.IsInsideTree()) inTree = inTree.GetParent();
        return inTree?.GetViewport()?.GetVisibleRect().Size ?? new Vector2(1080f, SafeAreaCanvas.MinPortraitHeight);
    }

    /// <summary>A full-screen choice screen's size; before its first layout that is its parent's, or the canvas.</summary>
    private static Vector2 ScreenSize(Control screen, Vector2 canvas)
    {
        if (screen.Size is { X: > 1f, Y: > 1f }) return screen.Size;
        return screen.GetParent() is Control { Size: { X: > 1f, Y: > 1f } } parent ? parent.Size : canvas;
    }

    private static int CountOf(Control screen, string field) =>
        screen.GetType().GetField(field, InstAll)?.GetValue(screen) is IEnumerable list ? list.Cast<object>().Count() : 0;

    private PortraitControlSnapshot CaptureChoice(Control control)
    {
        _choiceSnapshots.Add(control.GetInstanceId());
        return Capture(control);
    }

    /// <summary>
    /// The Choose and Skip buttons (the card reward's alternatives, the other choice screens' Skip and the Choose button the
    /// phone adds) are 96 x 25 points in the game. In portrait each is 44 points tall and as wide as its picture then is, less
    /// when its row has no room for that: the picture keeps its shape, so the button is then taller than its picture. The game
    /// animates the button's scale (hover and press), so the button is given a larger minimum size, not a scale; the picture
    /// follows the size by its anchors, and the text is given a larger font limit.
    /// </summary>
    private Vector2 GrowChoiceButton(Control button, Vector2 canvas)
    {
        ulong id = button.GetInstanceId();
        if (!_choiceButtons.TryGetValue(id, out ChoiceButton? state))
        {
            state = new ChoiceButton(new PortraitControlSnapshot(button, captureVisible: false), button.CustomMinimumSize, button.PivotOffset);
            if (button.GetNodeOrNull<Control>("Label") is { } text)
            {
                state.LabelLeft = text.OffsetLeft;
                state.LabelRight = text.OffsetRight;
                state.LabelMaxFont = text.GetType().GetProperty("MaxFontSize", InstAll)?.GetValue(text) is int max ? max : 0;
            }
            _choiceButtons[id] = state;
        }

        Vector2 size = ChoiceButtonSize(button, state, canvas);
        if (button.CustomMinimumSize != size) button.CustomMinimumSize = size;
        if (button.PivotOffset != size / 2f) button.PivotOffset = size / 2f;
        if (state.Applied == size) return size;
        state.Applied = size;
        if (button.GetNodeOrNull<Control>("Label") is { } label)
        {
            float wider = size.X / state.BaseSize.X;
            int font = state.LabelMaxFont > 0 ? (int)MathF.Round(state.LabelMaxFont * Math.Min(wider, ChoiceMaxFontGrowth)) : 0;
            SetButtonLabel(label, font, state.LabelLeft * wider, state.LabelRight * wider);
        }
        if (_logged.Add(id))
            GD.Print($"Portrait overlay: {button.GetType().Name} {button.Name} of {button.GetParent()?.Name} is {size.X:F0}x{size.Y:F0} (was {state.BaseSize.X:F0}x{state.BaseSize.Y:F0}).");
        return size;
    }

    private Vector2 ChoiceButtonSize(Control button, ChoiceButton state, Vector2 canvas)
    {
        Control? parent = button.GetParent() as Control;
        Vector2 scale = parent != null && parent.IsInsideTree() ? parent.GetGlobalTransformWithCanvas().Scale : Vector2.One;
        float scaleX = Math.Max(scale.X, 0.01f), scaleY = Math.Max(scale.Y, 0.01f);
        Vector2 baseSize = state.BaseSize;
        float height = Math.Max(baseSize.Y, PortraitBands.MinTarget / scaleY);
        float width = baseSize.X * height / baseSize.Y;
        float room;
        if (parent is HBoxContainer box)
        {
            int count = Math.Max(1, box.GetChildren().OfType<Control>().Count(c => c.Visible && !c.IsQueuedForDeletion()));
            room = (canvas.X / scaleX - 2f * ChoiceSideMargin - (count - 1) * box.GetThemeConstant("separation")) / count;
        }
        else
        {
            // Beside the other of the pair (Choose and Skip), in the row its screen gives them.
            float row = parent != null && _buttonRows.TryGetValue(parent.GetInstanceId(), out (Vector2 Centre, float Width) given)
                ? given.Width
                : canvas.X / scaleX - 2f * ChoiceSideMargin;
            room = (row - PhoneChoiceConfirm.ButtonGap) / 2f;
        }
        width = Math.Max(baseSize.X, Math.Min(width, room));
        return new Vector2(MathF.Floor(width), MathF.Round(height));
    }

    /// <summary>The game's label fits its text between a smallest and a largest font size, whenever its size changes.</summary>
    private static void SetButtonLabel(Control label, int maxFont, float left, float right)
    {
        Type type = label.GetType();
        if (maxFont > 0) type.GetProperty("MaxFontSize", InstAll)?.SetValue(label, maxFont);
        label.OffsetLeft = left;
        label.OffsetRight = right;
        if (maxFont > 0 && label.IsInsideTree()) type.GetMethod("AdjustFontSize", InstAll, Type.EmptyTypes)?.Invoke(label, null);
    }

    private static void RestoreChoiceButton(Control button, ChoiceButton state)
    {
        if (state.Applied == default) return;
        state.Applied = default;
        if (button.GetParent() is Container container)
        {
            // A container places its own children: only the size goes back, and it lays them out again.
            button.CustomMinimumSize = state.MinSize;
            button.PivotOffset = state.Pivot;
            container.QueueSort();
        }
        else
        {
            state.Snapshot.Restore(button);
        }
        if (button.GetNodeOrNull<Control>("Label") is { } label)
            SetButtonLabel(label, state.LabelMaxFont, state.LabelLeft, state.LabelRight);
    }

    private void LayoutChoiceScreen(Control screen, Vector2 canvas)
    {
        string? typeName = screen.GetType().FullName;
        if (typeName == ChooseCardTypeName)
        {
            Window? root = screen.IsInsideTree() ? screen.GetWindow() : (Engine.GetMainLoop() as SceneTree)?.Root;
            LayoutChooseCard(screen, canvas, PortraitLayout.ActiveRelicBandHeight(root));
        }
        else if (typeName == ChooseBundleTypeName)
        {
            Window? root = screen.IsInsideTree() ? screen.GetWindow() : (Engine.GetMainLoop() as SceneTree)?.Root;
            LayoutChooseBundle(screen, canvas, PortraitLayout.ActiveRelicBandHeight(root));
        }
        else if (typeName == ChooseRelicTypeName)
        {
            LayoutChooseRelic(screen, canvas);
        }
    }

    /// <summary>
    /// The choose a card screen puts its cards in one row at 0.8 of their size, 340 units apart: three cards are small on the
    /// tall screen and four run off it. In portrait they use the same framing math as card rewards (two to a row, an odd last
    /// card centred, a reserved tooltip band between cards and Choose/Skip, and Home-indicator clearance). In a fight the peek
    /// button keeps the bottom left corner, so Choose and Skip take the rest of that row.
    /// </summary>
    private void LayoutChooseCard(Control screen, Vector2 canvas, float relicBandHeight)
    {
        // Without the phone's Choose button the game's own layout stays: its Skip button is not placed by anyone here.
        if (!PhoneChoiceConfirm.Active || screen.GetNodeOrNull<Control>("CardRow") is not { } row) return;
        ulong screenId = screen.GetInstanceId();
        List<Control> holders = row.GetChildren().OfType<Control>().Where(h => !h.IsQueuedForDeletion()).ToList();
        int count = holders.Count > 0 ? holders.Count : CountOf(screen, "_cards");
        if (count <= 0) return;

        Vector2 size = ScreenSize(screen, canvas);
        Vector2 centre = size / 2f;
        int rows = count <= 2 ? 1 : (count + 1) / 2;
        // The banner rises to just under the active relic strip, as on the card reward, so the cards can grow.
        float lift = (Engine.GetMainLoop() as SceneTree)?.Root is { } root
            ? PortraitBetweenLayout.BannerLift(size, PortraitLayout.ComputeCapHeight(root), relicBandHeight) : 0f;
        PortraitBetweenLayout.LiftBanner(screen.GetNodeOrNull<Control>("Banner"), size, lift, _liftedChoiceBanners);
        float bannerBottom = centre.Y - ChoiceBannerBottom - lift;
        float safeBottom = PortraitBetweenLayout.SafeCanvasBottom(screen, size.Y);
        PortraitRewardLayout layout = PortraitBetweenMath.ComputePortraitRewardLayout(
            count, size.X, size.Y, bannerBottom, safeBottom, PortraitBands.MinTarget, ChoiceCardWidth, ChoiceCardHeight);
        float cardScale = layout.CardScale;
        float rowScale = cardScale / ChoiceHolderScale;

        CaptureChoice(row);
        var scale = new Vector2(rowScale, rowScale);
        if (row.Scale != scale) row.Scale = scale;
        float rowY = layout.BlockCentreY - centre.Y;
        if (Math.Abs(row.OffsetTop - rowY) > 0.25f || Math.Abs(row.OffsetBottom - rowY) > 0.25f)
        {
            row.OffsetTop = rowY;
            row.OffsetBottom = rowY;
        }

        float buttonsTop = layout.AlternativesTopY;
        float peekBottom = PhoneActionPlacement.BottomSafeLimit(size.Y, safeBottom, extraMargin: 36f, minFloor: PeekBottomMargin);
        float peekTop = size.Y - peekBottom - PeekSize;
        // The peek button comes and goes with the screen's own visibility: decide only while the screen shows.
        if (!_besidePeek.TryGetValue(screenId, out bool besidePeek) || screen.IsVisibleInTree())
            _besidePeek[screenId] = besidePeek = PeekShown(screen) && buttonsTop + PortraitBands.MinTarget > peekTop - ChoiceSideMargin;
        float left = besidePeek ? PeekSideMargin + PeekSize + ChoiceSideMargin : ChoiceSideMargin;
        float right = size.X - ChoiceSideMargin;
        _buttonRows[screenId] = (new Vector2((left + right) / 2f - centre.X, buttonsTop + PortraitBands.MinTarget / 2f - centre.Y), right - left);

        if (holders.Count == 0) return;
        // A card keeps its slot: the game moves a hovered card to the end of the row, so the row's order is not the cards'.
        if (!_cardOrders.TryGetValue(screenId, out List<ulong>? order)) _cardOrders[screenId] = order = new List<ulong>();
        order.RemoveAll(id => !holders.Any(h => h.GetInstanceId() == id));
        bool fresh = false;
        foreach (Control holder in holders)
        {
            if (order.Contains(holder.GetInstanceId())) continue;
            order.Add(holder.GetInstanceId());
            fresh = true;
        }
        IReadOnlyList<GridSlot> slots = PortraitBetweenMath.RewardSlots(
            order.Count, ChoiceCardWidth * cardScale, ChoiceCardHeight * cardScale, layout.GapX, layout.GapY);
        PortraitCardGrid.Place(screen, holders, order, slots, rowScale, fresh, Tween.TransitionType.Cubic);
        if (fresh && _logged.Add(screenId))
            GD.Print($"Portrait overlay: choose a card laid out, {order.Count} cards at {cardScale:F2} in {rows} row(s), buttons {(besidePeek ? "beside the peek button" : "centred")} at y {buttonsTop:F0}.");
    }

    /// <summary>
    /// Reflows NChooseABundleSelectionScreen from one wide horizontal row into a 2-over-1 portrait grid under the lifted
    /// banner, keeping all fanned cards inside the 1080-wide canvas and Skip clear of the Home indicator.
    /// </summary>
    private void LayoutChooseBundle(Control screen, Vector2 canvas, float relicBandHeight)
    {
        Control? row = screen.GetNodeOrNull<Control>("%BundleRow") ?? screen.GetNodeOrNull<Control>("BundleRow");
        if (row == null) return;
        ulong screenId = screen.GetInstanceId();
        List<Control> holders = row.GetChildren().OfType<Control>().Where(h => !h.IsQueuedForDeletion()).ToList();
        int count = holders.Count > 0 ? holders.Count : CountOf(screen, "_bundles");
        if (count <= 0) return;

        Vector2 size = ScreenSize(screen, canvas);
        Vector2 centre = size * 0.5f;
        float lift = (Engine.GetMainLoop() as SceneTree)?.Root is { } root
            ? PortraitBetweenLayout.BannerLift(size, PortraitLayout.ComputeCapHeight(root), relicBandHeight) : 0f;
        PortraitBetweenLayout.LiftBanner(screen.GetNodeOrNull<Control>("Banner"), size, lift, _liftedChoiceBanners);
        float bannerBottom = centre.Y - ChoiceBannerBottom - lift;
        float safeBottom = PortraitBetweenLayout.SafeCanvasBottom(screen, size.Y);
        PortraitRewardLayout layout = PortraitBetweenMath.ComputePortraitBundleLayout(
            count, size.X, size.Y, bannerBottom, safeBottom, PortraitBands.MinTarget, BundleWidth, BundleHeight);
        float bundleScale = layout.CardScale;

        CaptureChoice(row);
        var scale = new Vector2(bundleScale, bundleScale);
        if (!row.Scale.IsEqualApprox(scale)) row.Scale = scale;
        float rowY = layout.BlockCentreY - centre.Y;
        if (Math.Abs(row.OffsetTop - rowY) > 0.25f || Math.Abs(row.OffsetBottom - rowY) > 0.25f)
        {
            row.OffsetTop = rowY;
            row.OffsetBottom = rowY;
        }

        if (screen.GetNodeOrNull<Control>("%SkipButton") is { } skip && skip.Visible)
        {
            bool animating = skip.GetType().GetField("_animInTween", InstAll)?.GetValue(skip) is Tween { } tw && tw.IsValid() && tw.IsRunning();
            if (!animating)
            {
                CaptureChoice(skip);
                float skipH = Math.Max(PortraitBands.MinTarget, skip.CustomMinimumSize.Y);
                float skipTop = layout.AlternativesTopY - centre.Y;
                if (Math.Abs(skip.OffsetTop - skipTop) > 0.5f || Math.Abs(skip.OffsetBottom - (skipTop + skipH)) > 0.5f)
                {
                    skip.OffsetTop = skipTop;
                    skip.OffsetBottom = skipTop + skipH;
                }
            }
        }

        if (holders.Count == 0) return;
        if (!_bundleOrders.TryGetValue(screenId, out List<ulong>? order)) _bundleOrders[screenId] = order = new List<ulong>();
        order.RemoveAll(id => !holders.Any(h => h.GetInstanceId() == id));
        bool fresh = false;
        foreach (Control holder in holders)
        {
            ulong hid = holder.GetInstanceId();
            _bundleOriginalPositions.TryAdd(hid, holder.Position);
            if (order.Contains(hid)) continue;
            order.Add(hid);
            fresh = true;
        }

        IReadOnlyList<GridSlot> slots = PortraitBetweenMath.RewardSlots(
            order.Count, BundleWidth * bundleScale, BundleHeight * bundleScale, layout.GapX, layout.GapY);
        for (int i = 0; i < holders.Count; i++)
        {
            int idx = order.IndexOf(holders[i].GetInstanceId());
            if (idx < 0 || idx >= slots.Count) continue;
            var pos = new Vector2(slots[idx].CenterX / bundleScale, slots[idx].CenterY / bundleScale + BundleOriginOffsetY);
            if (holders[i].Position.DistanceSquaredTo(pos) > 0.25f)
                holders[i].Position = pos;
        }
        if (fresh && _logged.Add(screenId))
            GD.Print($"Portrait overlay: choose a bundle laid out, {order.Count} bundles at {bundleScale:F2} in 2-over-1 grid.");
    }

    /// <summary>
    /// Whether the screen's peek button shows (it does in a fight). Before the screen is ready the button still has its scene's
    /// visibility, so the fight is asked.
    /// </summary>
    private static bool PeekShown(Control screen)
    {
        if ((screen.GetNodeOrNull<Control>("%PeekButton") ?? screen.GetNodeOrNull<Control>("PeekButton")) is not { } peek) return false;
        if (screen.IsNodeReady()) return peek.Visible;
        try
        {
            Type? manager = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.Combat.CombatManager");
            object? instance = manager?.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            if (instance != null && manager!.GetProperty("IsInProgress", InstAll)?.GetValue(instance) is bool fighting) return fighting;
        }
        catch (Exception)
        {
            // Not known: keep the button's corner free.
        }
        return true;
    }

    private void RestoreChooseCard(Control screen)
    {
        if (!_cardOrders.TryGetValue(screen.GetInstanceId(), out List<ulong>? order)) return;
        if (screen.GetType().GetField("_cardTween", InstAll)?.GetValue(screen) is Tween { } tween && tween.IsValid()) tween.Kill();
        for (int i = 0; i < order.Count; i++)
        {
            if (GodotObject.InstanceFromId(order[i]) is not Control holder || !GodotObject.IsInstanceValid(holder)) continue;
            // The game's own row.
            holder.Position = new Vector2((i - (order.Count - 1) / 2f) * ChoiceCardRowSpacing, 0f);
            holder.Modulate = Colors.White;
        }
    }

    /// <summary>
    /// The relic choice shows its relics 47 points across in one row in the middle of the screen. In portrait the row is drawn
    /// larger (up to 1.6 times, less when more relics are offered) about the middle, and Choose and Skip keep their distance
    /// under it, where the picked relic's tip opens.
    /// </summary>
    private void LayoutChooseRelic(Control screen, Vector2 canvas)
    {
        if (!PhoneChoiceConfirm.Active || screen.GetNodeOrNull<Control>("RelicRow") is not { } row) return;
        int count = row.GetChildren().OfType<Control>().Count(h => !h.IsQueuedForDeletion());
        if (count == 0) count = CountOf(screen, "_relics");
        if (count <= 0) return;

        Vector2 size = ScreenSize(screen, canvas);
        float drawn = RelicHolderSize * RelicHolderScale;
        float span = (count - 1) * RelicSpacing + drawn;
        float rowScale = Math.Clamp((size.X - 2f * PreviewMargin) / span, 0.6f, RelicMaxRowScale);
        PortraitControlSnapshot snap = CaptureChoice(row);
        var scale = new Vector2(rowScale, rowScale);
        if (row.Scale != scale) row.Scale = scale;
        // The relics' middle is half a holder right of the row's origin: bring it to the middle of the screen.
        float rowX = -RelicHolderSize / 2f * rowScale;
        if (Math.Abs(row.OffsetLeft - rowX) > 0.25f || Math.Abs(row.OffsetRight - rowX) > 0.25f)
        {
            row.OffsetLeft = rowX;
            row.OffsetRight = rowX;
        }
        float relicsBottom = snap.InitialOffsetTop + (RelicHolderSize + drawn) / 2f * rowScale;
        ulong screenId = screen.GetInstanceId();
        _buttonRows[screenId] = (new Vector2(0f, relicsBottom + RelicTipRoom + PortraitBands.MinTarget / 2f), size.X - 2f * ChoiceSideMargin);
        if (_logged.Add(screenId))
            GD.Print($"Portrait overlay: relic choice laid out, {count} relics at {rowScale:F2} of the game's size.");
    }

    /// <summary>
    /// A potion's popup (Use and Discard, 82 x 30 points) opens centred under its slot. In portrait the slots stand in their own
    /// row at the left of the screen, where a centred popup would run past the left edge, so the popup is drawn larger about its
    /// top middle so each button is 44 points tall, sits just under the slot, and is moved inside the screen; the potion's tip,
    /// which the game places beside the popup's first place, is placed again beside the moved popup.
    /// </summary>
    private void FitPotionPopup(Control popup, Vector2 canvas)
    {
        ulong id = popup.GetInstanceId();
        if (_fittedPopups.ContainsKey(id) || !popup.IsNodeReady()) return;
        Control? parent = popup.GetParent() as Control;
        Vector2 parentScale = parent?.GetGlobalTransformWithCanvas().Scale ?? Vector2.One;
        float buttonHeight = popup.GetNodeOrNull<Control>("%UseButton") is { Size.Y: > 1f } use ? use.Size.Y : 86f;
        float grow = Math.Clamp(PortraitBands.MinTarget / (buttonHeight * Math.Max(parentScale.Y, 0.01f)), 1f, PotionPopupMaxScale);
        _fittedPopups[id] = (popup.Position, popup.Scale);

        popup.Scale = new Vector2(grow, grow);
        if (parent is { Size.Y: > 1f }) popup.Position = new Vector2(popup.Position.X, parent.Size.Y + PotionPopupGap);
        Rect2 rect = popup.GetGlobalRect();
        float dx = 0f;
        if (rect.End.X > canvas.X - EdgeMargin) dx = canvas.X - EdgeMargin - rect.End.X;
        if (FindVisibleMapLegendPill() is { } legendPill)
        {
            Rect2 pillRect = legendPill.GetGlobalRect().Grow(8f);
            var shifted = new Rect2(rect.Position + new Vector2(dx, 0f), rect.Size);
            if (shifted.Intersects(pillRect))
                dx = Math.Min(dx, pillRect.Position.X - EdgeMargin - rect.End.X);
        }
        if (rect.Position.X + dx < EdgeMargin) dx = EdgeMargin - rect.Position.X;
        if (Math.Abs(dx) > 0.5f)
        {
            popup.Position += new Vector2(dx / Math.Max(parentScale.X, 0.01f), 0f);
            PlacePotionPointer(popup, parent?.GetGlobalRect().GetCenter().X ?? rect.GetCenter().X);
        }
        PlacePopupTips(popup);
        GD.Print($"Portrait overlay: potion popup drawn at {grow:F2} and moved {dx:F0} to stay inside the screen.");
    }

    private void PlacePotionPointer(Control popup, float slotX)
    {
        // The arrow is part of both the panel and the top button's pressed artwork.
        _potionPointer ??= new Shader
        {
            Code = """
                shader_type canvas_item;
                uniform float tip;
                uniform float shoulder;
                varying vec4 vertex_color;

                void vertex() {
                    vertex_color = COLOR;
                }

                void fragment() {
                    vec2 uv = UV;
                    float corner = 0.07;
                    if (uv.y < shoulder && uv.x > corner && uv.x < 1.0 - corner) {
                        float radius = min(0.17, min(tip, 1.0 - tip) - corner - 0.02);
                        if (uv.x < tip - radius) {
                            uv.x = mix(corner, 0.33, (uv.x - corner) / (tip - radius - corner));
                        } else if (uv.x > tip + radius) {
                            uv.x = mix(0.67, 1.0 - corner, (uv.x - tip - radius) / (1.0 - corner - tip - radius));
                        } else {
                            uv.x = 0.5 + (uv.x - tip) * 0.17 / radius;
                        }
                    }
                    COLOR = texture(TEXTURE, uv) * vertex_color;
                }
                """
        };
        Align("Container", 0.25f);
        Align("Container/UseButton/Background", 0.42f);

        void Align(string path, float shoulder)
        {
            if (popup.GetNodeOrNull<TextureRect>(path) is not { Material: null } part) return;
            Rect2 rect = part.GetGlobalRect();
            if (rect.Size.X <= 1f) return;
            var material = new ShaderMaterial { Shader = _potionPointer };
            material.SetShaderParameter("tip", Math.Clamp((slotX - rect.Position.X) / rect.Size.X, 0.16f, 0.84f));
            material.SetShaderParameter("shoulder", shoulder);
            part.Material = material;
        }
    }

    private static Button? FindVisibleMapLegendPill()
    {
        PropertyInfo? instanceProp = typeof(NGame).Assembly
            .GetType(PortraitBetweenLayout.MapScreenTypeName)?
            .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (instanceProp?.GetValue(null) is not Control map || !GodotObject.IsInstanceValid(map) || !map.IsVisibleInTree())
            return null;
        Button? pill = PortraitBetweenLayout.LegendPill(map);
        return pill != null && GodotObject.IsInstanceValid(pill) && pill.IsVisibleInTree() ? pill : null;
    }

    /// <summary>Places the potion's tip set beside the popup where it stands, by the game's own placement.</summary>
    private static void PlacePopupTips(Control popup)
    {
        try
        {
            if (popup.GetNodeOrNull<Control>("%HoverTipBounds") is not { } bounds || !bounds.IsInsideTree()) return;
            PropertyInfo? instance = typeof(NGame).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (instance?.GetValue(null) is not Node game || !GodotObject.IsInstanceValid(game)) return;
            if (typeof(NGame).GetProperty("HoverTipsContainer", InstAll)?.GetValue(game) is not Node container) return;
            foreach (Node set in container.GetChildren())
            {
                Type type = set.GetType();
                if (set.IsQueuedForDeletion() || !ReferenceEquals(type.GetField("_owner", InstAll)?.GetValue(set), bounds)) continue;
                MethodInfo? Align(Type first) => type.GetMethods(InstAll).FirstOrDefault(m => m.Name == "SetAlignment" &&
                    m.GetParameters() is { Length: 2 } p && p[0].ParameterType == first && p[1].ParameterType.IsEnum);
                Transform2D xform = bounds.GetGlobalTransform();
                var drawn = new Rect2(xform.Origin, bounds.Size * xform.Scale);
                if (Align(typeof(Rect2)) is { } byRect)
                {
                    byRect.Invoke(set, [drawn, Enum.Parse(byRect.GetParameters()[1].ParameterType, "Right")]);
                    return;
                }
                // Where SetAlignment takes only a control, the tip is placed by the control's own scale
                // rather than the enlarged popup's, so the text tip is then moved out to the popup's drawn edge.
                if (Align(typeof(Control)) is not { } byControl) return;
                byControl.Invoke(set, [bounds, Enum.Parse(byControl.GetParameters()[1].ParameterType, "Right")]);
                if (type.GetField("_textHoverTipContainer", InstAll)?.GetValue(set) is Control text)
                    text.GlobalPosition += new Vector2(drawn.Size.X - bounds.Size.X * bounds.Scale.X, 0f);
                return;
            }
        }
        catch (Exception)
        {
            // The tip stays where the game put it.
        }
    }

    /// <summary>
    /// The card inspect screen's upgrade tickbox is 22 points tall. It is a row (box, text) that centres its content, so in
    /// portrait the row is made 44 points tall and the picture stays as it is; it starts a little higher so it clears the card.
    /// </summary>
    private void GrowInspectTickbox(Control tickbox)
    {
        PortraitControlSnapshot snap = CaptureChoice(tickbox);
        float parentScale = tickbox.GetParent() is Control parent ? Math.Max(parent.GetGlobalTransformWithCanvas().Scale.Y, 0.01f) : 1f;
        float height = MathF.Round(PortraitBands.MinTarget / parentScale);
        if (height <= snap.InitialOffsetBottom - snap.InitialOffsetTop) return;
        var minimum = new Vector2(snap.InitialCustomMinimumSize.X, height);
        if (tickbox.CustomMinimumSize != minimum) tickbox.CustomMinimumSize = minimum;
        float top = snap.InitialOffsetTop - InspectTickboxRaise;
        if (Math.Abs(tickbox.OffsetTop - top) > 0.25f || Math.Abs(tickbox.OffsetBottom - (top + height)) > 0.25f)
        {
            tickbox.OffsetTop = top;
            tickbox.OffsetBottom = top + height;
        }
        if (_logged.Add(tickbox.GetInstanceId())) GD.Print($"Portrait overlay: the inspect screen's upgrade tickbox is {height:F0} tall.");
    }

    /// <summary>The "ViewUpgrades" box a View Upgrades tickbox stands in (the deck view and the deck's select screens).</summary>
    private static Control? ViewUpgradesBox(Control tickbox)
    {
        for (Node? node = tickbox.GetParent(); node != null; node = node.GetParent())
            if (node is Control { Name: var name } box && name == "ViewUpgrades") return box;
        return null;
    }

    /// <summary>
    /// The View Upgrades tickbox in the bottom left corner of the deck and its select screens is a 64 unit tall box drawn at 0.75
    /// (17 points, its text 7). In portrait the box is drawn 44 points tall from its bottom left corner (its text about 18
    /// points), lifted clear of the Home indicator while staying below the Back button.
    /// </summary>
    private void GrowViewUpgrades(Control box, Vector2 canvas)
    {
        if (box.Size.Y < 1f) return;
        PortraitControlSnapshot snap = CaptureChoice(box);
        float parentScale = box.GetParent() is Control parent ? Math.Max(parent.GetGlobalTransformWithCanvas().Scale.Y, 0.01f) : 1f;
        float scale = PortraitBands.MinTarget / (box.Size.Y * parentScale);
        if (scale <= snap.InitialScale.Y) return;
        var target = new Vector2(scale, scale);
        var pivot = new Vector2(0f, box.Size.Y);
        if (box.Scale != target) box.Scale = target;
        if (box.PivotOffset != pivot) box.PivotOffset = pivot;
        float safeBottom = PortraitBetweenLayout.SafeCanvasBottom(box, canvas.Y);
        bool hasPeek = box.GetParent() is Control host && PeekShown(host);
        PortraitGridFooterLayout footer = PortraitBetweenMath.ComputePortraitGridFooter(
            canvas.X, canvas.Y, safeBottom, hasViewUpgrades: true, hasPeek, hasLeftButton: false, hasRightButton: false, PortraitBands.MinTarget);
        float left = hasPeek ? PeekSideMargin + PeekSize + PeekSideMargin : snap.InitialOffsetLeft;
        if (Math.Abs(box.OffsetLeft - left) > 0.25f)
        {
            box.OffsetRight = left + snap.InitialOffsetRight - snap.InitialOffsetLeft;
            box.OffsetLeft = left;
        }
        float bottom = -footer.ViewUpgradesBottomMargin / parentScale;
        float top = bottom - (snap.InitialOffsetBottom - snap.InitialOffsetTop);
        if (Math.Abs(box.OffsetBottom - bottom) > 0.25f || Math.Abs(box.OffsetTop - top) > 0.25f)
        {
            box.OffsetTop = top;
            box.OffsetBottom = bottom;
        }
        if (_logged.Add(box.GetInstanceId())) GD.Print($"Portrait overlay: View Upgrades drawn at {scale:F2} in {box.GetParent()?.GetType().Name}.");
    }

    /// <summary>
    /// The confirm button of the card selection screens is 38 points tall and slides in and out by its position, which the game
    /// works out from its size: its touch area grows above and below it instead (<see cref="PhoneHitArea"/>).
    /// </summary>
    private void GrowSelectionConfirm(Control confirm)
    {
        if (confirm.Size.Y < 1f) return;
        float parentScale = confirm.GetParent() is Control parent ? Math.Max(parent.GetGlobalTransformWithCanvas().Scale.Y, 0.01f) : 1f;
        float pad = (PortraitBands.MinTarget / parentScale - confirm.Size.Y) / 2f;
        if (pad < 0.5f) return;
        ulong id = confirm.GetInstanceId();
        if (_confirmPads.TryGetValue(id, out float applied) && Math.Abs(applied - pad) < 0.5f) return;
        _confirmPads[id] = pad;
        PhoneHitArea.Grow(confirm, 0f, pad, 0f, pad);
        if (_logged.Add(id)) GD.Print($"Portrait overlay: confirm button of {confirm.GetParent()?.GetType().Name} takes touches {pad:F0} above and below it.");
    }

    private void RestoreChoices()
    {
        foreach ((ulong id, ChoiceButton state) in _choiceButtons)
            if (GodotObject.InstanceFromId(id) is Control button && GodotObject.IsInstanceValid(button))
                RestoreChoiceButton(button, state);
        foreach (ulong id in _chooseCardScreens)
            if (GodotObject.InstanceFromId(id) is Control screen && GodotObject.IsInstanceValid(screen))
                RestoreChooseCard(screen);
        foreach ((ulong id, Vector2 originalPos) in _bundleOriginalPositions)
            if (GodotObject.InstanceFromId(id) is Control holder && GodotObject.IsInstanceValid(holder))
                holder.Position = originalPos;
        _bundleOriginalPositions.Clear();
        _bundleOrders.Clear();
        _buttonRows.Clear();
        _besidePeek.Clear();
        PortraitBetweenLayout.RestoreBanners(_liftedChoiceBanners);
        foreach (ulong id in _choiceSnapshots)
            if (_snapshots.TryGetValue(id, out PortraitControlSnapshot? snapshot) && GodotObject.InstanceFromId(id) is Control control &&
                GodotObject.IsInstanceValid(control))
                snapshot.Restore(control);
        foreach ((ulong id, (Vector2 position, Vector2 scale)) in _fittedPopups)
        {
            if (GodotObject.InstanceFromId(id) is not Control popup || !GodotObject.IsInstanceValid(popup)) continue;
            popup.Scale = scale;
            popup.Position = position;
            foreach (string path in new[] { "Container", "Container/UseButton/Background" })
                if (popup.GetNodeOrNull<TextureRect>(path) is { Material: ShaderMaterial material } part &&
                    material.Shader == _potionPointer) part.Material = null;
            PlacePopupTips(popup);
        }
        _fittedPopups.Clear();
        foreach (ulong id in _confirmPads.Keys)
            if (GodotObject.InstanceFromId(id) is Control confirm && GodotObject.IsInstanceValid(confirm))
                PhoneHitArea.Remove(confirm);
        _confirmPads.Clear();
    }

    private void PruneChoices()
    {
        static bool Dead(ulong id) => !GodotObject.IsInstanceIdValid(id);
        _choiceButtonIds.RemoveWhere(Dead);
        _chooseCardScreens.RemoveWhere(Dead);
        _chooseBundleScreens.RemoveWhere(Dead);
        _chooseRelicScreens.RemoveWhere(Dead);
        _choiceSnapshots.RemoveWhere(Dead);
        _potionPopups.RemoveWhere(Dead);
        _inspectTickboxes.RemoveWhere(Dead);
        _viewUpgrades.RemoveWhere(Dead);
        _liftedChoiceBanners.RemoveWhere(Dead);
        _selectionConfirms.RemoveWhere(Dead);
        foreach (ulong id in _choiceButtons.Keys.Where(Dead).ToList()) _choiceButtons.Remove(id);
        foreach (ulong id in _buttonRows.Keys.Where(Dead).ToList()) _buttonRows.Remove(id);
        foreach (ulong id in _cardOrders.Keys.Where(Dead).ToList()) _cardOrders.Remove(id);
        foreach (ulong id in _bundleOrders.Keys.Where(Dead).ToList()) _bundleOrders.Remove(id);
        foreach (ulong id in _bundleOriginalPositions.Keys.Where(Dead).ToList()) _bundleOriginalPositions.Remove(id);
        foreach (ulong id in _besidePeek.Keys.Where(Dead).ToList()) _besidePeek.Remove(id);
        foreach (ulong id in _fittedPopups.Keys.Where(Dead).ToList()) _fittedPopups.Remove(id);
        foreach (ulong id in _confirmPads.Keys.Where(Dead).ToList()) _confirmPads.Remove(id);
    }

    public void RestoreLandscape()
    {
        _phoneFtues.Restore();
        RestoreChoices();
        RestoreGameOverButtons();
        if (_sphereDialogue is { } saved && GodotObject.InstanceFromId(saved.Box) is Node2D bubble && bubble.GetParent() is Node2D dialogue)
        {
            bubble.Position = new Vector2(saved.X, bubble.Position.Y);
            bubble.Scale = saved.Scale;
            dialogue.Position = new Vector2(dialogue.Position.X, saved.Y);
        }
        _sphereDialogue = null;
        _gameOverCentreY.Clear();
        foreach ((ulong id, TextServer.AutowrapMode mode) in _wrapModes)
            if (GodotObject.InstanceFromId(id) is RichTextLabel label && GodotObject.IsInstanceValid(label))
                label.AutowrapMode = mode;
        _wrapModes.Clear();
        foreach (ulong id in _ancientBgs)
            if (GodotObject.InstanceFromId(id) is Control bg && GodotObject.IsInstanceValid(bg) && bg.HasMethod("OnWindowChange"))
                bg.Call("OnWindowChange");
        foreach ((ulong id, PortraitControlSnapshot snapshot) in _snapshots)
            if (GodotObject.InstanceFromId(id) is Control control && GodotObject.IsInstanceValid(control))
                snapshot.Restore(control);
    }

    public void PruneDead()
    {
        foreach (ulong id in _snapshots.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _snapshots.Remove(id);
        _ftues.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _previewRows.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _ancientBgs.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _peekButtons.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        _gameOvers.RemoveWhere(id => !GodotObject.IsInstanceIdValid(id));
        foreach (ulong id in _gameOverCentreY.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _gameOverCentreY.Remove(id);
        foreach (ulong id in _wrapModes.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _wrapModes.Remove(id);
        foreach (ulong id in _gameOverButtons.Keys.Where(k => !GodotObject.IsInstanceIdValid(k)).ToList()) _gameOverButtons.Remove(id);
        PruneChoices();
    }

    private PortraitControlSnapshot Capture(Control control)
    {
        if (!_snapshots.TryGetValue(control.GetInstanceId(), out PortraitControlSnapshot? snap))
            _snapshots[control.GetInstanceId()] = snap = new PortraitControlSnapshot(control, captureVisible: false);
        return snap;
    }
}
