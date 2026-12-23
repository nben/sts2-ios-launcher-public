using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using STS2Mobile.Platform;

namespace STS2Mobile.GameHost;

/// <summary>
/// The launcher's way into the game. The launcher creates this by name once the game's files are present, after it has
/// registered this assembly's scripts and the game's. Nothing in the launcher's assembly refers to a game type.
/// </summary>
public sealed partial class GameEntry : Node, IGameEntry
{
    private const string GameScene = "res://scenes/game.tscn";
    private const string ModCatalog = "user://game/builtin-mods.json";
    private readonly PhoneGraphics _graphics = new();
    private readonly ModImportFlow _mods = new();
    private NGame? _game;

    /// <inheritdoc />
    public bool GameCreated { get; private set; }

    public GameEntry()
    {
        // The launcher constructs the entry after loading the prepared game and before it offers Play.
        if (OS.GetEnvironment("STS2_PROOF_OFFLINE") == "1") PortraitProof.VerifyOfflineSimulator();
    }

    public override void _Ready()
    {
        AddChild(_graphics);
        AddChild(_mods);
    }

    /// <inheritdoc />
    public async Task StartAsync()
    {
        System.Net.Http.HttpClient.DefaultProxy = new GameNetworkProxy(ModStartWatch.ConnectionRefused);
        // Play runs this again after a start that failed, so the handlers come off first and each report is made once.
        NetworkNameCheck.Refused -= ModStartWatch.HostRefused;
        NetworkNameCheck.Refused += ModStartWatch.HostRefused;
        SteamCallWatch.ModCall -= ModStartWatch.SteamCallMade;
        SteamCallWatch.ModCall += ModStartWatch.SteamCallMade;
        PrepareMods();
        UnlockAllApplier.Bind(ProjectSettings.GlobalizePath("user://launcher"));
        using var scene = ResourceLoader.Load<PackedScene>(GameScene) ?? throw new InvalidDataException($"The game's scene {GameScene} is missing.");
        var game = scene.Instantiate<NGame>();
        GameCreated = true;
        GetTree().Root.AddChild(game);
        await game.GameStartupComplete;
        if (game.MainMenu == null) throw new InvalidOperationException("The game did not reach its main menu.");
        if (ModLaunchSettings.Enabled) ModStartWatch.MainMenuReached();
        _game = game;
        _graphics.GameStarted();
        StartAutomaticPlay();
        if (OS.GetEnvironment("STS2_PORTRAIT_PROOF").Length > 0)
            _ = RunPortraitProofAfterLauncherHidesAsync(game);
    }

    private async Task RunPortraitProofAfterLauncherHidesAsync(NGame game)
    {
        for (int frame = 0; frame < 3; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await PortraitProof.RunIfRequestedAsync(GetTree(), game);
    }

    /// <summary>
    /// <c>STS2_AUTOSLAY=&lt;seed&gt;</c> has the game's own automatic player start a new run, for measuring long play with nobody
    /// there. It replaces the saved run and quits at the end, so it is for test installs only. The game keeps it out of release
    /// builds behind a check that is always true, so it is reached by name here.
    /// </summary>
    private static void StartAutomaticPlay()
    {
        string seed = OS.GetEnvironment("STS2_AUTOSLAY");
        if (seed.Length == 0) return;
        var player = typeof(NGame).Assembly.GetType("MegaCrit.Sts2.Core.AutoSlay.AutoSlayer", throwOnError: true)!;
        MethodInfo start = player.GetMethod("Start")!;
        // Builds differ in what follows the seed (a log file, or a mode, a log file and a popups switch); a null mode is a standard run.
        object?[] arguments = start.GetParameters().Select(p => p.Position == 0 ? seed : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        start.Invoke(Activator.CreateInstance(player), arguments);
    }

    /// <inheritdoc />
    public void FlushSaves()
    {
        if (_game == null || !SaveManager.Instance.IsProfileInitialized) return;
        SaveManager.Instance.SaveSettings();
        SaveManager.Instance.SavePrefsFile();
        SaveManager.Instance.SaveProgressFile();
        SaveManager.Instance.SaveProfile();
    }

    /// <summary>
    /// Readies mods for the game's mod loader, which runs during the game's own startup, after this. The built-in code mods, woven
    /// into the game at preparation and listed in its catalog, get their manifests in the app's mods folder, and the assembly hook
    /// finds their assemblies beside the game. The imported mods that are turned on are published to the mods folder (a mod without
    /// code as its manifest and pack only), those with an assembly may patch the game with Harmony, and each gets its approved relay.
    /// </summary>
    private static void PrepareMods()
    {
        if (!ModLaunchSettings.Enabled)
        {
            GD.Print("Mods are off: no mod assemblies, manifests or packs are loaded.");
            return;
        }
        string? catalog = Godot.FileAccess.FileExists(ModCatalog) ? Godot.FileAccess.GetFileAsString(ModCatalog) : null;
        ModStartWatch.Begin(ProjectSettings.GlobalizePath("user://launcher"));
        HarmonyHost.Install(catalog == null ? null : BuiltInMods.GameHarmony(catalog));
        if (BuiltInMods.All.Count == 0 && catalog != null)
            BuiltInMods.Register(BuiltInMods.ParseCatalog(catalog), id => Assembly.Load(new AssemblyName(id)), message => GD.Print(message));
        BuiltInMods.WriteManifests(ProjectSettings.GlobalizePath("user://mods"), ProjectSettings.GlobalizePath("user://game"));
        var selection = ModSelectionSettings.Read(ProjectSettings.GlobalizePath("user://launcher"));
        BuiltInMods.UseImported(ModPackageImport.PublishMods(ProjectSettings.GlobalizePath("user://" + ModPackageImport.FolderName), ProjectSettings.GlobalizePath("user://mods"),
            BuiltInMods.All.Select(mod => mod.Id).ToArray(), selection.DisabledIds));
        PhoneRelayConnector.Register(ProjectSettings.GlobalizePath("user://" + ModPackageImport.FolderName));
    }
}
