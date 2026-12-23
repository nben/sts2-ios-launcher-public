using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using QRCoder;
using STS2Mobile.Launcher;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>
/// Presentation only: builds the launcher's controls, switches between screens and reports the player's actions.
/// Each screen has a navigation bar at the top, a scrolling page and an action dock at the bottom.
/// </summary>
public sealed partial class LauncherView
{
    private const int QrPixels = 540;
    private const float ContentWidth = 1040;
    private const string AppName = "STS2 Mobile";
    private const string CloseLabel = "Close the app";

    private readonly Control _root;
    private readonly ColorRect _backdrop;
    private readonly MarginContainer _frame;
    private readonly Button _back;
    private readonly Label _backLabel;
    private readonly Control _backChevron;
    private readonly Label _navTitle;
    private readonly Button _navRight;
    private readonly ColorRect _navDivider;
    private readonly ColorRect _dockDivider;
    private readonly ScrollContainer _pageScroll;
    private readonly VBoxContainer _page;
    private readonly Label _heading;
    private readonly PanelContainer _notice;
    private readonly Control _noticeIconHost;
    private readonly Label _noticeTitle;
    private readonly Label _noticeText;
    private readonly PanelContainer _homeHero;
    private readonly ClimbRail _climb = new();
    private readonly PanelContainer _progressCard;
    private readonly Control _spinner;
    private readonly ProgressBar _bar;
    private readonly Label _percentLabel;
    private readonly Label _progressText;
    private readonly Label _status;
    private readonly PanelContainer _formCard;
    private readonly LauncherControls.LauncherField _accountField;
    private readonly LauncherControls.LauncherField _passwordField;
    private readonly LauncherControls.LauncherField _guardCodeField;
    private readonly LineEdit _account;
    private readonly LineEdit _password;
    private readonly LineEdit _guardCode;
    private readonly Label _formError;
    private readonly Button _formSubmit;
    private readonly PanelContainer _qrFrame;
    private readonly TextureRect _qr;
    private readonly VBoxContainer _rows;
    private readonly VBoxContainer _accountSection;
    private readonly VBoxContainer _dockWrap;
    private readonly VBoxContainer _dock;

    private readonly Button _useAccount;
    private readonly Button _useQr;
    private readonly Button _choiceFirst;
    private readonly Button _choiceSecond;
    private readonly Button _play;
    private readonly Button _signInAgain;
    private readonly Button _download;
    private readonly Button _chooseVersion;
    private readonly Button _deleteGame;

    private readonly List<Button> _dynamicButtons = [];
    private readonly Control[] _switchable;
    private readonly EdgeSwipeDetector _edgeSwipe = new();
    private LauncherChoiceTone _choiceFirstTone = LauncherChoiceTone.Primary;
    private bool _hasLargeTitle;
    private string _compactNavTitle = AppName;
    private float _leftSafeInset;
    private (int Left, int Right, int Top, int Bottom)? _appliedMargins;
    private int _screenGeneration;
    private string? _lastLogged;
    private Notice? _currentNotice;
    private Action? _lastDynamicRebuild;
    private bool _refreshingTheme;
    private int? _themeRefreshScroll;
    private readonly Queue<string> _autoTap = new((OS.GetEnvironment("STS2_AUTO_TAP") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries));

    public event Action<string, string>? PasswordSignInRequested;
    public event Action? QrSignInRequested;
    public event Action<string>? GuardCodeSubmitted;
    public event Action? BackRequested;
    private event Action<bool>? ChoiceMade;
    public event Action? PlayRequested;
    public event Action? ManageRequested;
    public event Action? ModsToggleRequested;
    public event Action? DeleteRequested;
    public event Action? SignInAgainRequested;
    public event Action? AccountRequested;
    public event Action? TokenLockRequested;
    public event Action? SteamMultiplayerToggled;
    public event Action? SignOutRequested;
    public event Action? CloudSavesRequested;
    public event Action? CloudGetRequested;
    public event Action<bool>? DownloadRequested;

    public SetupStep? Step { get; set; }

    public int ScrollPosition => _pageScroll.ScrollVertical;

    internal VBoxContainer PageContent => _page;

    public bool CanGoBack => _root.Visible && _back.Visible;

    public LauncherView(Control root)
    {
        _root = root;
        root.Theme = LauncherTheme.Create();
        _backdrop = new ColorRect { Color = LauncherTheme.Canvas, AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(_backdrop);

        _frame = new MarginContainer { AnchorRight = 1, AnchorBottom = 1 };
        root.AddChild(_frame);

        var shell = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        shell.AddThemeConstantOverride("separation", 0);
        _frame.AddChild(shell);

        var navBar = new HBoxContainer { CustomMinimumSize = new Vector2(0, LauncherTheme.MinTouchTarget), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        navBar.AddThemeConstantOverride("separation", 12);
        var leftSlot = new Control { CustomMinimumSize = new Vector2(220, LauncherTheme.MinTouchTarget), MouseFilter = Control.MouseFilterEnum.Pass };
        leftSlot.AddChild(LauncherControls.MakeBackButton(() => BackRequested?.Invoke(), out _back, out _backLabel, out _backChevron));
        navBar.AddChild(leftSlot);

        _navTitle = LauncherTheme.Text(AppName, LauncherTheme.BodyStrong, LauncherTheme.NavTitleSize, LauncherTheme.Ink);
        _navTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _navTitle.VerticalAlignment = VerticalAlignment.Center;
        _navTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _navTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        navBar.AddChild(_navTitle);

        var rightSlot = new HBoxContainer { CustomMinimumSize = new Vector2(220, LauncherTheme.MinTouchTarget), Alignment = BoxContainer.AlignmentMode.End };
        _navRight = LauncherTheme.MakeButton("About", LauncherTheme.AccentQuietButton, () =>
        {
            DeviceHaptics.LightTap();
            AboutRequested?.Invoke();
        });
        _navRight.CustomMinimumSize = new Vector2(160, LauncherTheme.MinTouchTarget);
        _navRight.Visible = false;
        rightSlot.AddChild(_navRight);
        navBar.AddChild(rightSlot);

        shell.AddChild(navBar);
        _navDivider = new ColorRect { Color = LauncherTheme.Separator, CustomMinimumSize = new Vector2(0, 2), MouseFilter = Control.MouseFilterEnum.Ignore };
        shell.AddChild(_navDivider);

        // Scrolls on every screen, so content is not cut off on shorter iPhones.
        _pageScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ScrollDeadzone = 24,
        };
        _pageScroll.GetVScrollBar().ValueChanged += _ => UpdateNavChrome();
        _pageScroll.ScrollStarted += CancelPressedScrollButtons;
        shell.AddChild(_pageScroll);

        var pageWrap = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        pageWrap.AddThemeConstantOverride("margin_top", 24);
        pageWrap.AddThemeConstantOverride("margin_bottom", 32);
        pageWrap.AddThemeConstantOverride("margin_right", 6);
        _pageScroll.AddChild(pageWrap);

        _page = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _page.AddThemeConstantOverride("separation", 28);
        pageWrap.AddChild(_page);

        _heading = LauncherTheme.Text("", LauncherTheme.Heading, LauncherTheme.LargeTitleSize, LauncherTheme.Ink);
        _heading.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        _notice = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        var noticeRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        noticeRow.AddThemeConstantOverride("separation", 22);
        _noticeIconHost = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin, MouseFilter = Control.MouseFilterEnum.Ignore };
        _noticeIconHost.AddThemeConstantOverride("margin_top", 4);
        noticeRow.AddChild(_noticeIconHost);
        var noticeLines = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        noticeLines.AddThemeConstantOverride("separation", 6);
        _noticeTitle = LauncherTheme.Text("", LauncherTheme.BodyStrong, LauncherTheme.BodySize, LauncherTheme.Success);
        _noticeTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noticeText = LauncherTheme.Text("", LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.Ink);
        _noticeText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noticeText.AddThemeConstantOverride("line_spacing", 6);
        noticeLines.AddChild(_noticeTitle);
        noticeLines.AddChild(_noticeText);
        noticeRow.AddChild(noticeLines);
        _notice.AddChild(noticeRow);

        _homeHero = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _homeHero.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 32));

        _progressCard = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _progressCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 34));
        var progressBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        progressBox.AddThemeConstantOverride("separation", 24);
        var progressHeader = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        progressHeader.AddThemeConstantOverride("separation", 24);
        _spinner = LauncherControls.MakeSpinner(64);
        progressHeader.AddChild(_spinner);
        _progressText = LauncherTheme.Text("", LauncherTheme.Body, LauncherTheme.BodySize, LauncherTheme.Ink);
        _progressText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _progressText.AddThemeConstantOverride("line_spacing", 8);
        _progressText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _progressText.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        progressHeader.AddChild(_progressText);
        _percentLabel = LauncherTheme.Text("", LauncherTheme.Figures, LauncherTheme.RowTitleSize, LauncherTheme.Accent);
        _percentLabel.CustomMinimumSize = new Vector2(140f, 0f);
        _percentLabel.HorizontalAlignment = HorizontalAlignment.Right;
        _percentLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        progressHeader.AddChild(_percentLabel);
        progressBox.AddChild(progressHeader);
        _bar = new ProgressBar { MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 18), MouseFilter = Control.MouseFilterEnum.Ignore };
        progressBox.AddChild(_bar);
        _progressCard.AddChild(progressBox);

        _status = LauncherTheme.Text("", LauncherTheme.Body, LauncherTheme.BodySize, LauncherTheme.InkSecondary);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeConstantOverride("line_spacing", 10);

        _accountField = new LauncherControls.LauncherField("Steam account name", LineEdit.VirtualKeyboardTypeEnum.Default, secret: false, trimOnPaste: true);
        _passwordField = new LauncherControls.LauncherField("Password", LineEdit.VirtualKeyboardTypeEnum.Password, secret: true, trimOnPaste: false);
        _guardCodeField = new LauncherControls.LauncherField("Steam Guard code", LineEdit.VirtualKeyboardTypeEnum.Default, secret: false, trimOnPaste: true);
        _account = _accountField.Input;
        _password = _passwordField.Input;
        _guardCode = _guardCodeField.Input;
        _accountField.Changed += OnFormInputChanged;
        _passwordField.Changed += OnFormInputChanged;
        _guardCodeField.Changed += OnFormInputChanged;
        _formError = LauncherTheme.Text("", LauncherTheme.Body, LauncherTheme.CaptionSize, LauncherTheme.DestructiveText);
        _formError.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _formError.Visible = false;
        _formSubmit = LauncherTheme.MakeButton("", LauncherTheme.PrimaryButton, () =>
        {
            if (_guardCodeField.Root.Visible) SubmitGuardCode();
            else SubmitCredentials();
        });
        _account.TextSubmitted += _ => _password.GrabFocus();
        _password.TextSubmitted += _ => SubmitCredentials();
        _guardCode.TextSubmitted += _ => SubmitGuardCode();

        _formCard = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _formCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 32));
        var formBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        formBox.AddThemeConstantOverride("separation", 20);
        formBox.AddChild(_accountField.Root);
        formBox.AddChild(_passwordField.Root);
        formBox.AddChild(_guardCodeField.Root);
        formBox.AddChild(_formError);
        formBox.AddChild(_formSubmit);
        _formCard.AddChild(formBox);

        _qr = new TextureRect
        {
            CustomMinimumSize = new Vector2(QrPixels, QrPixels),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        // Scanners need the light margin around the code to find it.
        _qrFrame = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, Visible = false, MouseFilter = Control.MouseFilterEnum.Pass };
        _qrFrame.AddThemeStyleboxOverride("panel", LauncherTheme.Box(Colors.White, Colors.Transparent, 0, 28, 36, 36));
        _qrFrame.AddChild(_qr);

        _rows = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 30);

        _accountSection = new VBoxContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _accountSection.AddThemeConstantOverride("separation", 28);

        _dockWrap = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _dockWrap.AddThemeConstantOverride("separation", 0);
        _dockDivider = new ColorRect { Color = LauncherTheme.Separator, CustomMinimumSize = new Vector2(0, 2), MouseFilter = Control.MouseFilterEnum.Ignore };
        _dockWrap.AddChild(_dockDivider);
        var dockPad = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        dockPad.AddThemeConstantOverride("margin_top", 22);
        dockPad.AddThemeConstantOverride("margin_bottom", 8);
        _dock = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _dock.AddThemeConstantOverride("separation", 16);
        dockPad.AddChild(_dock);
        _dockWrap.AddChild(dockPad);
        shell.AddChild(_dockWrap);

        _play = MakePrimaryAction("Play", () => PlayRequested?.Invoke());
        _download = MakePrimaryAction("", () => DownloadRequested?.Invoke(true));
        _useAccount = MakePrimaryAction("Sign in with a Steam account", () => ShowCredentials());
        _useQr = MakeSecondaryAction("Scan a QR code with Steam on another device", () => QrSignInRequested?.Invoke());
        _choiceFirst = LauncherTheme.MakeButton("", LauncherTheme.PrimaryButton, () =>
        {
            if (_choiceFirstTone == LauncherChoiceTone.Primary) DeviceHaptics.PrimaryTap();
            else DeviceHaptics.Warning();
            ChoiceMade?.Invoke(true);
        });
        _choiceSecond = MakeSecondaryAction("", () => ChoiceMade?.Invoke(false));
        _chooseVersion = MakeSecondaryAction("Choose a version", () => DownloadRequested?.Invoke(false));
        _signInAgain = MakeSecondaryAction("Sign in again", () => SignInAgainRequested?.Invoke());
        _deleteGame = MakeDangerAction("Delete the game", () => DeleteRequested?.Invoke());

        foreach (Button button in new[] { _play, _download, _useAccount, _useQr, _choiceFirst, _choiceSecond, _chooseVersion, _signInAgain, _deleteGame })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _dock.AddChild(button);
        }

        foreach (Control control in new Control[] { _heading, _notice, _homeHero, _climb.Control, _progressCard, _status, _formCard, _qrFrame, _rows, _accountSection })
            _page.AddChild(control);

        Control[] version = CreateVersionControls(_page, _dock);
        Control[] mods = CreateModControls(_page, _dock);
        Control[] workshop = CreateWorkshopControls(_page, _dock);
        Control[] settings = CreateSettingsControls(_page);
        Control[] tools = CreateToolsControls(_page, _dock);
        Control[] cloud = CreateCloudControls(_page);
        Control[] backups = CreateBackupControls(_page, _dock);

        _switchable =
        [
            _back, _navRight, _heading, _homeHero, _progressCard, _formCard, _accountField.Root, _passwordField.Root, _guardCodeField.Root, _formSubmit,
            _qrFrame, _rows, _accountSection, _play, _download, _useAccount, _useQr, _choiceFirst, _choiceSecond,
            _chooseVersion, _signInAgain, _deleteGame,
            .. version, .. mods, .. workshop, .. settings, .. tools, .. cloud, .. backups,
        ];

        root.GetViewport().SizeChanged += FitToScreen;
        FitToScreen();
        Callable.From(FitToScreen).CallDeferred();
    }

    public void ShowEntry(EntryScreen screen, bool canGoBack = false)
    {
        var visible = new List<Control>();
        _dynamicButtons.Clear();
        switch (screen.Kind)
        {
            case EntryKind.SignIn:
                visible.AddRange([_useAccount, _useQr, _navRight]);
                break;
            case EntryKind.GetGame:
                _download.Text = screen.PrimaryAction;
                visible.AddRange([_download, _navRight]);
                break;
            default:
                BuildHomeHero(screen);
                BuildHomeSections(screen.Rows, screen.SteamMultiplayer);
                visible.Add(_homeHero);
                visible.Add(_rows);
                visible.Add(_play);
                break;
        }
        if (screen.Kind == EntryKind.GetGame && screen.OfferGameVersion) visible.Add(_chooseVersion);
        if (screen.OfferSignInAgain) visible.Add(_signInAgain);
        if (canGoBack) visible.Add(_back);

        // On Home, the Hero card carries the game title and readiness line, so they are not repeated above it.
        bool isHome = screen.Kind == EntryKind.Home;
        string statusText = isHome && !screen.OfferSignInAgain ? "" : screen.Status;
        Show(isHome ? null : screen.Heading, statusText, form: false, navTitle: isHome ? AppName : screen.Heading, visible: visible.ToArray());
        if (isHome) _lastDynamicRebuild = () => ShowEntry(screen, canGoBack);
    }

    public void RefreshTheme(bool rebuildCurrentScreen = true)
    {
        _root.Theme = LauncherTheme.Create();
        _backdrop.Color = LauncherTheme.Canvas;
        _navDivider.Color = LauncherTheme.Separator;
        _dockDivider.Color = LauncherTheme.Separator;
        _navTitle.AddThemeColorOverride("font_color", LauncherTheme.Ink);
        _backLabel.AddThemeColorOverride("font_color", LauncherTheme.Accent);
        _backChevron.QueueRedraw();
        _heading.AddThemeColorOverride("font_color", LauncherTheme.Ink);
        _homeHero.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 32));
        _progressCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 36, padY: 34));
        _progressText.AddThemeColorOverride("font_color", LauncherTheme.Ink);
        _percentLabel.AddThemeColorOverride("font_color", LauncherTheme.Accent);
        _spinner.QueueRedraw();
        _status.AddThemeColorOverride("font_color", LauncherTheme.InkSecondary);
        _formCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 32));
        _formError.AddThemeColorOverride("font_color", LauncherTheme.DestructiveText);
        _accountField.ApplyTheme();
        _passwordField.ApplyTheme();
        _guardCodeField.ApplyTheme();
        _workshopField.ApplyTheme();
        _cloudTable.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 32, padY: 28));
        _cloudSame.AddThemeColorOverride("font_color", LauncherTheme.InkSecondary);
        _workshopSearchCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 28, padY: 24));
        _climb.ApplyTheme();
        ApplyNoticeStyle(_currentNotice);
        if (!rebuildCurrentScreen || _lastDynamicRebuild is not { } rebuild) return;
        _refreshingTheme = true;
        _themeRefreshScroll = ScrollPosition;
        try
        {
            rebuild();
        }
        finally
        {
            _refreshingTheme = false;
            _themeRefreshScroll = null;
        }
    }

    public void ShowStart(string status, bool canGoBack = false)
    {
        _dynamicButtons.Clear();
        if (canGoBack) Show("Sign in to Steam", status, form: false, navTitle: "Sign in", visible: [_useAccount, _useQr, _back]);
        else Show("Sign in to Steam", status, form: false, navTitle: AppName, visible: [_useAccount, _useQr, _navRight]);
    }

    public void ShowAccount(string account, bool lockToken, bool tokenLocked)
    {
        _dynamicButtons.Clear();
        ClearChildren(_accountSection);
        string device = LauncherTheme.DeviceNoun();

        var accountCard = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        accountCard.AddThemeStyleboxOverride("panel", LauncherTheme.CardBox(padX: 34, padY: 28));
        var idRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        idRow.AddThemeConstantOverride("separation", 26);
        idRow.AddChild(LauncherIcons.Badge(LauncherIconKind.Account, LauncherTheme.Accent, LauncherTheme.OnAccent, 88, 46));
        var idText = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        idText.AddThemeConstantOverride("separation", 6);
        idText.AddChild(LauncherTheme.Text(account, LauncherTheme.BodyStrong, LauncherTheme.CardTitleSize, LauncherTheme.Ink));
        var note = LauncherTheme.Text($"Kept encrypted under a key in this {device}'s Keychain. Password is not saved.", LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        idText.AddChild(note);
        idRow.AddChild(idText);
        accountCard.AddChild(idRow);
        _accountSection.AddChild(accountCard);

        string? lockSub = lockToken && !tokenLocked ? $"No passcode set on this {device}" : null;
        var security = LauncherControls.Section("Security", out var secRows, SteamAccount.Describe(lockToken, tokenLocked, device));
        var lockRow = LauncherControls.MakeToggleRow(
            SteamAccount.LockButton(lockToken),
            "Face ID or passcode lock",
            lockSub,
            lockToken && tokenLocked,
            LauncherIconKind.Lock,
            lockToken && tokenLocked ? LauncherTheme.Success : LauncherTheme.NeutralWell,
            LauncherTheme.OnAccent,
            () => TokenLockRequested?.Invoke(),
            out var lockBtn);
        secRows.AddChild(lockRow);
        _dynamicButtons.Add(lockBtn);
        _accountSection.AddChild(security);

        var actionsGroup = LauncherControls.Section("Account", out var actRows,
            "Signing in with another account keeps the game and each account's saves separate.");
        var switchRow = LauncherControls.MakeGroupedRow(
            "Sign in again", "Switch Steam account", "Sign in with a different account or refresh credentials", null, null,
            LauncherIconKind.Refresh, LauncherTheme.NeutralWell, LauncherTheme.OnAccent, disclosure: true, destructive: false,
            () => SignInAgainRequested?.Invoke(),
            out var switchBtn);
        var signOutRow = LauncherControls.MakeGroupedRow(
            SignOut.ButtonLabel, "Sign out", $"Revoke this {device}'s Steam token and forget sign-in", null, null,
            LauncherIconKind.SignOut, LauncherTheme.Destructive, LauncherTheme.OnAccent, disclosure: false, destructive: true,
            () => SignOutRequested?.Invoke(),
            out var signOutBtn);
        actRows.AddChild(switchRow);
        actRows.AddChild(LauncherControls.InsetDivider(134));
        actRows.AddChild(signOutRow);
        _dynamicButtons.Add(switchBtn);
        _dynamicButtons.Add(signOutBtn);
        _accountSection.AddChild(actionsGroup);

        Show(null, "", form: false, navTitle: SignOut.Heading, visible: [_accountSection, _back]);
        _lastDynamicRebuild = () => ShowAccount(account, lockToken, tokenLocked);
    }

    public void ShowProgress(string status, double fraction, bool canGoBack = false)
    {
        _dynamicButtons.Clear();
        bool measured = fraction >= 0;
        _progressText.Text = status;
        _spinner.Visible = !measured;
        _bar.Visible = measured;
        _percentLabel.Visible = measured;
        if (measured)
        {
            double clamped = Math.Clamp(fraction, 0.0, 1.0);
            _bar.Indeterminate = false;
            _bar.Value = clamped;
            _percentLabel.Text = $"{(int)Math.Round(clamped * 100)}%";
        }
        var visible = new List<Control> { _progressCard };
        if (canGoBack) visible.Add(_back);
        string? heading = StepHeading();
        Show(heading, "", form: false, navTitle: heading ?? AppName, visible: visible.ToArray(), logOverride: status);
    }

    public void ShowOverEngine(string status, double fraction)
    {
        ShowProgress(status, fraction);
        SetupOverlay.Show(StepLine(), StepHeading() ?? AppName, status, (float)fraction, null);
    }

    public void ShowReopen(string status)
    {
        const string heading = "Open the app again";
        _dynamicButtons.Clear();
        SetNotice(null);
        Show(heading, status, form: false, navTitle: heading);
        SetupOverlay.Show(StepLine(), heading, status, -1, CloseLabel);
        if (_autoTap.Count == 0 || _autoTap.Peek() != CloseLabel) return;
        GD.Print("Auto tap: ", _autoTap.Dequeue());
        SetupOverlay.Press();
    }

    public void ShowCredentials(string status = "Your password is sent only to Steam, encrypted. It is not stored.")
    {
        _dynamicButtons.Clear();
        _formSubmit.Text = "Sign in";
        ClearFormError();
        _passwordField.ResetSecret();
        _passwordField.SetText("");
        _accountField.SyncAccessories();
        Show("Sign in to Steam", status, form: true, navTitle: "Sign in", visible: [_formCard, _accountField.Root, _passwordField.Root, _formSubmit, _back]);
        SyncFormSubmit();
        (_account.Text.Length == 0 ? _account : _password).GrabFocus();
    }

    public void ShowWorking(string status, bool canGoBack = false) => ShowProgress(status, -1, canGoBack);

    public void ShowGuardCode(string status)
    {
        _dynamicButtons.Clear();
        _formSubmit.Text = "Continue";
        ClearFormError();
        _guardCodeField.SetText("");
        Show("Steam Guard", status, form: true, navTitle: "Steam Guard", visible: [_formCard, _guardCodeField.Root, _formSubmit, _back]);
        SyncFormSubmit();
        _guardCode.GrabFocus();
    }

    public void ShowQr(Image code, string status)
    {
        _dynamicButtons.Clear();
        _qr.Texture = ImageTexture.CreateFromImage(code);
        Show("Scan with Steam", status, form: false, navTitle: "QR sign-in", visible: [_qrFrame, _back]);
    }

    /// <summary>Shows a question and waits for the player's answer: true for the first button, false for the second.</summary>
    public Task<bool> AskAsync(string question, string first, string? second = null, bool canGoBack = false, string? heading = null,
        CancellationToken cancel = default) =>
        AwaitChoiceAsync(() => ShowChoice(question, first, second, canGoBack, heading), cancel);

    /// <summary>Shows a cloud save question beside the two saves and waits for the player's answer.</summary>
    public Task<bool> AskCloudAsync(CloudSaveComparison comparison, string question, string first, string second, CancellationToken cancel,
        SaveSetKind? sendFrom = null) =>
        AwaitChoiceAsync(() => ShowCloudChoice(comparison, question, first, second, sendFrom), cancel);

    private async Task<bool> AwaitChoiceAsync(Action show, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Answered(bool choice) => answer.TrySetResult(choice);
        ChoiceMade += Answered;
        try
        {
            show();
            return await answer.Task.WaitAsync(cancel);
        }
        finally { ChoiceMade -= Answered; }
    }

    public void ShowChoice(string question, string first, string? second = null, bool canGoBack = false, string? heading = null)
    {
        _dynamicButtons.Clear();
        _choiceFirst.Text = first;
        _choiceFirstTone = LauncherChoiceStyle.Classify(first);
        _choiceFirst.ThemeTypeVariation = _choiceFirstTone switch
        {
            LauncherChoiceTone.Destructive => LauncherTheme.DestructiveFillButton,
            LauncherChoiceTone.Caution => LauncherTheme.CautionButton,
            _ => LauncherTheme.PrimaryButton,
        };
        _choiceSecond.Text = second ?? "";
        var visible = new List<Control> { _choiceFirst };
        if (second != null) visible.Add(_choiceSecond);
        if (canGoBack) visible.Add(_back);
        string? title = heading ?? StepHeading();
        Show(title, question, form: false, navTitle: title ?? AppName, visible: visible.ToArray());
    }

    public void ShowFatal(string status)
    {
        _dynamicButtons.Clear();
        Show(StepHeading(), status, form: false, navTitle: StepHeading() ?? AppName);
    }

    public void Hide()
    {
        ReleaseKeyboard();
        _root.Visible = false;
    }

    public static Image RenderChallenge(string challenge)
    {
        using var data = QRCodeGenerator.GenerateQrCode(challenge, QRCodeGenerator.ECCLevel.M);
        int size = data.ModuleMatrix.Count;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                image.SetPixel(x, y, data.ModuleMatrix[y][x] ? Colors.Black : Colors.White);
        return image;
    }

    public void SetNotice(Notice? notice)
    {
        _currentNotice = notice;
        ApplyNoticeStyle(notice);
        if (notice == null) return;
        if (notice.Succeeded) DeviceHaptics.Success();
        else DeviceHaptics.Error();
        GD.Print($"Notice ({(notice.Succeeded ? "done" : "failed")}): {notice.Title}: {notice.Text.ReplaceLineEndings(" ")}");
    }

    private void ApplyNoticeStyle(Notice? notice)
    {
        _notice.Visible = notice != null;
        if (notice == null) return;
        Color accent = notice.Succeeded ? LauncherTheme.SuccessText : LauncherTheme.DestructiveText;
        Color fill = notice.Succeeded ? LauncherTheme.SuccessFill : LauncherTheme.DestructiveFill;
        _notice.AddThemeStyleboxOverride("panel", LauncherTheme.Box(fill, Colors.Transparent, 0, LauncherTheme.CardRadius, 30, 24));
        ClearChildren(_noticeIconHost);
        _noticeIconHost.AddChild(LauncherIcons.Make(notice.Succeeded ? LauncherIconKind.Check : LauncherIconKind.Error, 44, accent, stroke: 4.5f));
        _noticeTitle.Text = notice.Title;
        _noticeTitle.AddThemeColorOverride("font_color", accent);
        _noticeText.Text = notice.Text;
        _noticeText.AddThemeColorOverride("font_color", LauncherTheme.Ink);
    }

    public void HandleEdgeSwipe(InputEvent @event)
    {
        if (!CanGoBack)
        {
            _edgeSwipe.Reset();
            return;
        }
        if (@event is InputEventScreenTouch touch)
        {
            if (touch.Pressed)
            {
                _edgeSwipe.OnTouchDown(touch.Index, touch.Position.X, touch.Position.Y, _leftSafeInset);
            }
            else if (_edgeSwipe.OnTouchUp(touch.Index, touch.Position.X, touch.Position.Y))
            {
                DeviceHaptics.LightTap();
                BackRequested?.Invoke();
                _root.GetViewport().SetInputAsHandled();
            }
        }
        else if (@event is InputEventScreenDrag drag)
        {
            _edgeSwipe.OnDrag(drag.Index, drag.Position.X, drag.Position.Y);
        }
    }

    private void Show(string? heading, string status, bool form, string? navTitle = null, Control[]? visible = null, string? logOverride = null, int? preserveScroll = null)
    {
        visible ??= [];
        _lastDynamicRebuild = null;
        int generation = ++_screenGeneration;
        if (!_refreshingTheme)
        {
            _edgeSwipe.Reset();
            ReleaseKeyboard();
        }
        _heading.Text = heading ?? "";
        _status.Text = status;
        foreach (Control control in _switchable) control.Visible = Array.IndexOf(visible, control) >= 0;

        _hasLargeTitle = !string.IsNullOrEmpty(heading);
        _compactNavTitle = navTitle ?? AppName;
        _heading.Visible = _hasLargeTitle;
        _status.Visible = status.Length > 0;
        if (!_qrFrame.Visible) _qr.Texture = null;

        // A form keeps its submit button in _formCard, so the dock stays hidden there.
        bool anyDock = false;
        foreach (Node child in _dock.GetChildren())
            if (child is Control ctrl && ctrl.Visible) { anyDock = true; break; }
        _dockWrap.Visible = !form && anyDock;

        int effectiveScroll = _themeRefreshScroll ?? preserveScroll ?? 0;
        int targetScroll = effectiveScroll > 0 ? effectiveScroll : 0;
        _pageScroll.ScrollVertical = targetScroll;
        UpdateNavChrome();
        if (targetScroll > 0)
        {
            Callable.From(() =>
            {
                if (_screenGeneration != generation) return;
                _pageScroll.ScrollVertical = targetScroll;
                UpdateNavChrome();
            }).CallDeferred();
        }
        DrawSteps(!form && !_qrFrame.Visible ? Step : null);

        if (_refreshingTheme) return;
        var buttons = new List<Button>();
        buttons.AddRange(_dynamicButtons);
        buttons.AddRange(visible.OfType<Button>());
        string logged = logOverride ?? status;
        if ((!_bar.Visible || _bar.Indeterminate) && logged != _lastLogged)
            GD.Print($"Screen [{Step?.ToString() ?? "-"}]: {logged.ReplaceLineEndings(" ")} | {string.Join(", ", buttons.Select(button => button.Text))}");
        _lastLogged = logged;
        PressAutoTap(buttons);
    }

    private void UpdateNavChrome()
    {
        bool scrolled = _pageScroll.ScrollVertical > 4;
        _navDivider.Visible = !_hasLargeTitle || scrolled;
        if (_hasLargeTitle)
            _navTitle.Text = _back.Visible ? (_pageScroll.ScrollVertical > 96 ? _compactNavTitle : "") : AppName;
        else
            _navTitle.Text = _compactNavTitle;
    }

    private void BuildHomeHero(EntryScreen screen)
    {
        ClearChildren(_homeHero);
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 18);

        var title = LauncherTheme.Text(screen.Heading, LauncherTheme.Heading, 70, LauncherTheme.Ink);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(title);

        // Pills only for states the player can act on; the rows below show the version and mods otherwise.
        var pills = new HFlowContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pills.AddThemeConstantOverride("h_separation", 14);
        pills.AddThemeConstantOverride("v_separation", 12);

        string versionValue = screen.Rows.FirstOrDefault(r => r.Label == EntryScreen.GameVersionRow)?.Value ?? "";
        if (versionValue == "Update available")
            pills.AddChild(LauncherControls.Pill(versionValue, LauncherTheme.AccentFill, LauncherTheme.Accent));

        string modsValue = screen.Rows.FirstOrDefault(r => r.Label == EntryScreen.ModsRow)?.Value ?? "";
        if (modsValue.StartsWith("Changes", StringComparison.Ordinal))
            pills.AddChild(LauncherControls.Pill("Mods pending", LauncherTheme.AccentFill, LauncherTheme.Accent));

        string toolsValue = screen.Rows.FirstOrDefault(r => r.Label == EntryScreen.ToolsRow)?.Value ?? "";
        if (!string.IsNullOrEmpty(toolsValue))
            pills.AddChild(LauncherControls.Pill(toolsValue, LauncherTheme.AccentFill, LauncherTheme.Accent));

        if (pills.GetChildCount() > 0) box.AddChild(pills);

        var readyRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        readyRow.AddThemeConstantOverride("separation", 14);
        var dot = new Control { CustomMinimumSize = new Vector2(18, 18), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        dot.Draw += () => dot.DrawCircle(new(9, 9), 7, LauncherTheme.Success);
        readyRow.AddChild(dot);
        string readyText = screen.Status.Contains("offline", StringComparison.OrdinalIgnoreCase)
            ? $"Installed on this {LauncherTheme.DeviceNoun()} - Ready to play offline"
            : $"Installed on this {LauncherTheme.DeviceNoun()} - Ready to play";
        var ready = LauncherTheme.Text(readyText, LauncherTheme.Body, LauncherTheme.SmallSize, LauncherTheme.InkSecondary);
        ready.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        ready.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        readyRow.AddChild(ready);
        box.AddChild(readyRow);

        _homeHero.AddChild(box);
    }

    private void BuildHomeSections(IReadOnlyList<HomeRow> rows, bool? steamMultiplayer)
    {
        ClearChildren(_rows);
        if (steamMultiplayer is bool multiplayer) AddSteamMultiplayerChoice(multiplayer);
        var byLabel = rows.ToDictionary(row => row.Label, StringComparer.Ordinal);

        string[] gameGroup = [EntryScreen.GameVersionRow, EntryScreen.CloudSavesRow, EntryScreen.ModsRow];
        string[] appGroup = [EntryScreen.SettingsRow, EntryScreen.AccountRow, EntryScreen.ToolsRow, EntryScreen.AboutRow];

        AddHomeGroup("Game & saves", gameGroup, byLabel);
        AddHomeGroup("Account & app", appGroup, byLabel);
    }

    private void AddHomeGroup(string title, string[] labels, Dictionary<string, HomeRow> byLabel)
    {
        var items = labels.Where(byLabel.ContainsKey).Select(label => byLabel[label]).ToList();
        if (items.Count == 0) return;
        var section = LauncherControls.Section(title, out var container);
        for (int i = 0; i < items.Count; i++)
        {
            var row = items[i];
            if (i > 0) container.AddChild(LauncherControls.InsetDivider(134));
            var (icon, well, glyph, valColor) = HomeRowStyle(row);
            string label = row.Label;
            var rowControl = LauncherControls.MakeGroupedRow(
                label, label, null, row.Value, valColor, icon, well, glyph, disclosure: true, destructive: false,
                () => OpenRow(label), out var button);
            container.AddChild(rowControl);
            _dynamicButtons.Add(button);
        }
        _rows.AddChild(section);
    }

    private void AddSteamMultiplayerChoice(bool on)
    {
        var section = LauncherControls.Section(ModSignIn.Heading, out var container);
        container.AddChild(LauncherControls.MakeToggleRow(ModSignIn.MultiplayerButton, ModSignIn.MultiplayerButton,
            on ? ModSignIn.MultiplayerOn : ModSignIn.MultiplayerOff, on, LauncherIconKind.Lock,
            on ? LauncherTheme.Accent : LauncherTheme.Success, LauncherTheme.OnAccent,
            () => SteamMultiplayerToggled?.Invoke(), out var button));
        _dynamicButtons.Add(button);
        _rows.AddChild(section);
    }

    private static (LauncherIconKind Icon, Color Well, Color Glyph, Color ValueColor) HomeRowStyle(HomeRow row) => row.Label switch
    {
        EntryScreen.GameVersionRow => (LauncherIconKind.GameVersion, LauncherTheme.Accent, LauncherTheme.OnAccent,
            row.Value == "Update available" ? LauncherTheme.Accent : LauncherTheme.InkSecondary),
        EntryScreen.CloudSavesRow => (LauncherIconKind.Cloud, LauncherTheme.Accent, LauncherTheme.OnAccent, LauncherTheme.InkSecondary),
        EntryScreen.ModsRow => (LauncherIconKind.Mods,
            row.Value == "On" ? LauncherTheme.Success : LauncherTheme.NeutralWell,
            LauncherTheme.OnAccent,
            row.Value == "On" ? LauncherTheme.SuccessText : row.Value.StartsWith("Changes", StringComparison.Ordinal) ? LauncherTheme.Accent : LauncherTheme.InkSecondary),
        EntryScreen.AccountRow => (LauncherIconKind.Account, LauncherTheme.NeutralWell, LauncherTheme.OnAccent, LauncherTheme.InkSecondary),
        EntryScreen.SettingsRow => (LauncherIconKind.Settings, LauncherTheme.NeutralWell, LauncherTheme.OnAccent, LauncherTheme.InkSecondary),
        EntryScreen.ToolsRow => (LauncherIconKind.Tools, LauncherTheme.NeutralWell, LauncherTheme.OnAccent,
            row.Value.Length > 0 ? LauncherTheme.Accent : LauncherTheme.InkSecondary),
        _ => (LauncherIconKind.About, LauncherTheme.NeutralWell, LauncherTheme.OnAccent, LauncherTheme.InkSecondary),
    };

    private void DrawSteps(SetupStep? current)
    {
        _climb.Control.Visible = current != null;
        if (current != null) _climb.Show(SetupSteps.For(current.Value));
    }

    private string? StepHeading() => Step switch
    {
        SetupStep.SignIn => "Sign in to Steam",
        SetupStep.Ownership => "Checking ownership",
        SetupStep.Download => "Get the game",
        SetupStep.Prepare => "Preparing the game",
        SetupStep.Effects => "Preparing effects",
        SetupStep.Reopen => "Open the app again",
        SetupStep.Play => "Starting the game",
        _ => null,
    };

    private string StepLine() => Step is { } current
        ? string.Join('\t', SetupSteps.For(current).Select(step => step.Label + "=" + (int)step.State))
        : "";

    private void OpenRow(string label)
    {
        SetNotice(null);
        switch (label)
        {
            case EntryScreen.ModsRow: ModsRequested?.Invoke(); break;
            case EntryScreen.GameVersionRow: ManageRequested?.Invoke(); break;
            case EntryScreen.CloudSavesRow:
                if (CloudSavesRequested != null) CloudSavesRequested.Invoke();
                else ShowCloudSaves();
                break;
            case EntryScreen.AccountRow: AccountRequested?.Invoke(); break;
            case EntryScreen.SettingsRow: SettingsRequested?.Invoke(); break;
            case EntryScreen.ToolsRow: ToolsRequested?.Invoke(); break;
            case EntryScreen.AboutRow: AboutRequested?.Invoke(); break;
        }
    }

    public void RefreshSafeArea() => FitToScreen();

    private void FitToScreen()
    {
        if (!GodotObject.IsInstanceValid(_root) || !_root.Visible) return;
        Vector2 canvas = _root.GetViewportRect().Size;
        Vector2I win = DisplayServer.WindowGetSize();
        Vector2I screen = DisplayServer.ScreenGetSize();
        Vector2I window = win.X > 0 && win.Y > 0 ? win : screen;
        Rect2I safe = DisplayServer.GetDisplaySafeArea();
        float scale = window.X > 0 ? canvas.X / window.X : 1;
        bool known = safe.Size.X > 0 && safe.Size.Y > 0 && window.X > 0;
        float top = known ? safe.Position.Y * scale : 0, bottom = known ? (window.Y - safe.End.Y) * scale : 0;
        float left = known ? safe.Position.X * scale : 0, right = known ? (window.X - safe.End.X) * scale : 0;
        double topFraction = SafeAreaCanvas.TopInset();
        if (topFraction > 0 && canvas.Y > 0) top = MathF.Max(top, (float)(topFraction * canvas.Y));
        _leftSafeInset = MathF.Max(left, 0f);
        float usable = canvas.X - _leftSafeInset - Math.Max(right, 0f);
        float side = Math.Max(LauncherTheme.SidePadding, (usable - ContentWidth) / 2);
        var margins = (
            Left: (int)(_leftSafeInset + side),
            Right: (int)(Math.Max(right, 0) + side),
            Top: (int)(Math.Max(top, 0) + 12),
            Bottom: (int)(Math.Max(bottom, 0) + 28));
        if (_appliedMargins == margins) return;
        _appliedMargins = margins;
        _frame.AddThemeConstantOverride("margin_left", margins.Left);
        _frame.AddThemeConstantOverride("margin_right", margins.Right);
        _frame.AddThemeConstantOverride("margin_top", margins.Top);
        _frame.AddThemeConstantOverride("margin_bottom", margins.Bottom);
        string debug = SafeAreaCanvas.DebugState() is { } state ? $" | {state}" : "";
        GD.Print($"Launcher safe area: canvas={canvas.X:0}x{canvas.Y:0} window={win.X}x{win.Y} screen={screen.X}x{screen.Y} safe=({safe.Position.X},{safe.Position.Y},{safe.Size.X},{safe.Size.Y}) topInset={topFraction:0.####} margins=({margins.Left},{margins.Top},{margins.Right},{margins.Bottom}){debug}");
    }

    private void PressAutoTap(List<Button> visible)
    {
        if (_autoTap.Count == 0 || visible.FirstOrDefault(button => button.Text == _autoTap.Peek()) is not { } button) return;
        GD.Print("Auto tap: ", _autoTap.Dequeue());
        Callable.From(() => button.EmitSignal(BaseButton.SignalName.Pressed)).CallDeferred();
    }

    private void OnFormInputChanged()
    {
        ClearFormError();
        SyncFormSubmit();
    }

    private void SyncFormSubmit()
    {
        if (!_formSubmit.Visible) return;
        _formSubmit.Disabled = _guardCodeField.Root.Visible
            ? string.IsNullOrWhiteSpace(_guardCode.Text)
            : string.IsNullOrWhiteSpace(_account.Text) || _password.Text.Length == 0;
    }

    private void ShowFormError(string message)
    {
        _formError.Text = message;
        _formError.Visible = true;
    }

    private void ClearFormError()
    {
        _formError.Text = "";
        _formError.Visible = false;
    }

    private void SubmitCredentials()
    {
        string account = _account.Text.Trim(), password = _password.Text;
        if (account.Length == 0 || password.Length == 0)
        {
            DeviceHaptics.Warning();
            ShowFormError(account.Length == 0 ? "Enter your Steam account name." : "Enter your Steam password.");
            (account.Length == 0 ? _account : _password).GrabFocus();
            SyncFormSubmit();
            return;
        }
        DeviceHaptics.PrimaryTap();
        ClearFormError();
        _passwordField.SetText("");
        _passwordField.ResetSecret();
        PasswordSignInRequested?.Invoke(account, password);
    }

    private void SubmitGuardCode()
    {
        string code = _guardCode.Text.Trim().ToUpperInvariant();
        if (code.Length == 0)
        {
            DeviceHaptics.Warning();
            ShowFormError("Enter the Steam Guard code.");
            _guardCode.GrabFocus();
            SyncFormSubmit();
            return;
        }
        DeviceHaptics.PrimaryTap();
        ClearFormError();
        _guardCodeField.SetText("");
        GuardCodeSubmitted?.Invoke(code);
    }

    private void ReleaseKeyboard()
    {
        foreach (LineEdit field in new[] { _account, _password, _guardCode, _workshopQuery })
            if (field.HasFocus()) field.ReleaseFocus();
    }

    private static Button MakePrimaryAction(string text, Action pressed) =>
        LauncherTheme.MakeButton(text, LauncherTheme.PrimaryButton, () =>
        {
            DeviceHaptics.PrimaryTap();
            pressed();
        });

    private static Button MakeSecondaryAction(string text, Action pressed) =>
        LauncherTheme.MakeButton(text, "Button", () =>
        {
            DeviceHaptics.LightTap();
            pressed();
        });

    private static Button MakeDangerAction(string text, Action pressed) =>
        LauncherTheme.MakeButton(text, LauncherTheme.DangerButton, () =>
        {
            DeviceHaptics.Warning();
            pressed();
        });

    private void CancelPressedScrollButtons() => CancelPressedButtonsIn(_page);

    private static void CancelPressedButtonsIn(Node node)
    {
        if (node is BaseButton button && !button.Disabled && button.IsPressed())
        {
            button.Disabled = true;
            button.Disabled = false;
        }
        foreach (Node child in node.GetChildren())
            CancelPressedButtonsIn(child);
    }

    private static void ClearChildren(Node container)
    {
        foreach (Node child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }
}
