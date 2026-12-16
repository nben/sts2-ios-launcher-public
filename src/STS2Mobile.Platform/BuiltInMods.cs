using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.Loader;
using System.Text.Json;

namespace STS2Mobile.Platform;

/// <summary>
/// Code mods on the phone. The catalog pins each woven assembly, and the host registers those before the game's loader starts.
/// Once the host allows runtime patching, an imported mod with an assembly runs with Harmony as on desktop: the loader loads its
/// <c>&lt;id&gt;/&lt;id&gt;.dll</c> from the app's mods folder, and Harmony patches the game while it runs. The loader controls initialization, dependencies and versions.
/// The launcher chooses the plain assembly when mods are off.
/// </summary>
public static class BuiltInMods
{
    private static readonly Dictionary<string, BuiltInMod> Catalog = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Assembly> Assemblies = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> ImportedHasDll = new(StringComparer.Ordinal);
    private static Action<string> _log = _ => { };
    private static string? _modsDirectory;
    private static Action<string, Assembly>? _runtimePatchAll;
    private static Action<Assembly> _runtimeLoaded = _ => { };
    private static string _unwovenRefusal = "imported mods with code are not set up to run for this launch, so only mods built into the app can run.";
    private static readonly string DisabledAnchor = Path.Combine(Path.GetTempPath(), "sts2-mods-disabled-" + Guid.NewGuid().ToString("N"), "app");

    public static IReadOnlyCollection<BuiltInMod> All => Catalog.Values;

    /// <summary>Reads the catalog preparation wrote beside the game's assembly. An empty or missing catalog means no code mods.</summary>
    public static IReadOnlyList<BuiltInMod> ParseCatalog(string json)
    {
        using var document = JsonDocument.Parse(json);
        var mods = new List<BuiltInMod>();
        foreach (var entry in document.RootElement.GetProperty("mods").EnumerateArray())
        {
            string id = entry.GetProperty("id").GetString() ?? "";
            if (!ModFiles.IsValidId(id)) throw new InvalidDataException("Invalid built-in mod id: " + id);
            string manifest = entry.GetProperty("manifest").GetString() ?? throw new InvalidDataException("Built-in mod without manifest: " + id);
            if (ModFiles.ManifestId(manifest) != id) throw new InvalidDataException("Built-in mod manifest id differs: " + id);
            mods.Add(new BuiltInMod(id, manifest,
                RequireSha(entry.GetProperty("sourceSha256").GetString(), id), RequireSha(entry.GetProperty("wovenSha256").GetString(), id),
                entry.GetProperty("patches").GetInt32(),
                entry.TryGetProperty("pckSha256", out var packSha) && packSha.ValueKind != JsonValueKind.Null ? RequireSha(packSha.GetString(), id) : null));
        }
        if (mods.Select(m => m.Id).Distinct(StringComparer.Ordinal).Count() != mods.Count) throw new InvalidDataException("Duplicate built-in mod id.");
        return mods;
    }

    /// <summary>
    /// Makes prepared mods available to the loader. Each assembly must carry the weaver's mark
    /// for the same source hash; anything else stops the start.
    /// </summary>
    public static void Register(IEnumerable<BuiltInMod> mods, Func<string, Assembly> compiledIn, Action<string> log)
    {
        if (!ModLaunchSettings.Enabled) throw new InvalidOperationException("Mods are off for this launch.");
        if (Catalog.Count != 0) throw new InvalidOperationException("Built-in mods are already registered.");
        _log = log;
        foreach (var mod in mods)
        {
            var assembly = compiledIn(mod.Id);
            var mark = assembly.GetCustomAttribute<WovenModAttribute>()
                ?? throw new InvalidDataException($"Built-in mod {mod.Id} was not prepared by the weaver.");
            if (mark.ModId != mod.Id || mark.SourceSha256 != mod.SourceSha256 || mark.Patches != mod.Patches)
                throw new InvalidDataException($"Built-in mod {mod.Id} does not match its catalog entry.");
            Catalog.Add(mod.Id, mod);
            Assemblies.Add(mod.Id, assembly);
            log($"Built-in mod {mod.Id}: {mod.Patches} patches woven at build time, source {mod.SourceSha256[..12]}.");
        }
    }

    /// <summary>
    /// Writes each built-in mod's manifest into the game's mods folder, so the game's loader finds it
    /// as it would on desktop. Manifests of built-in mods that are no longer compiled in are removed;
    /// nothing else in the folder is touched.
    /// </summary>
    public static void WriteManifests(string modsDirectory, string? preparedFolder = null)
    {
        if (!ModLaunchSettings.Enabled) return;
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(modsDirectory)) != "mods")
            throw new ArgumentException("The game's loader looks for a folder named mods.", nameof(modsDirectory));
        Directory.CreateDirectory(modsDirectory);
        _modsDirectory = Path.TrimEndingDirectorySeparator(modsDirectory);
        string listPath = Path.Combine(modsDirectory, ".builtin");
        var previous = File.Exists(listPath) ? File.ReadAllLines(listPath).Where(ModFiles.IsValidId).ToHashSet(StringComparer.Ordinal) : [];
        foreach (string id in previous.Where(id => !Catalog.ContainsKey(id)))
        {
            string stale = Path.Combine(modsDirectory, id, id + ".json");
            if (File.Exists(stale)) File.Delete(stale);
            string folder = Path.Combine(modsDirectory, id);
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        foreach (var mod in Catalog.Values)
        {
            string folder = Path.Combine(modsDirectory, mod.Id);
            Directory.CreateDirectory(folder);
            if (mod.PckSha256 != null)
            {
                if (preparedFolder == null) throw new InvalidDataException($"Mod {mod.Id}: prepared pack folder is missing.");
                string pack = Path.Combine(preparedFolder, mod.Id + ".pck");
                using (var input = File.OpenRead(pack))
                {
                    string hash = Convert.ToHexStringLower(SHA256.HashData(input));
                    if (hash != mod.PckSha256) throw new InvalidDataException($"Mod {mod.Id}: prepared pack hash differs.");
                    ModImport.CheckWovenPack(input);
                }
                WriteAtomic(Path.Combine(folder, mod.Id + ".pck"), partial => File.Copy(pack, partial, overwrite: true));
            }
            string path = Path.Combine(folder, mod.Id + ".json");
            if (!File.Exists(path) || File.ReadAllText(path) != mod.Manifest)
                WriteAtomic(path, partial => File.WriteAllText(partial, mod.Manifest));
        }
        WriteAtomic(listPath, partial => File.WriteAllLines(partial, Catalog.Keys.Order(StringComparer.Ordinal)));
    }

    private static void WriteAtomic(string destination, Action<string> writePartial)
    {
        string partial = destination + ".partial";
        try
        {
            writePartial(partial);
            File.Move(partial, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    /// <summary>
    /// Names the imported mods published into the mods folder for this start, each with whether it has an assembly (<c>&lt;id&gt;.dll</c>).
    /// The loader reads no manifest and loads no assembly but theirs and the built-in mods'.
    /// </summary>
    public static void UseImported(IEnumerable<(string Id, bool HasDll)> published)
    {
        ImportedHasDll.Clear();
        foreach (var (id, hasDll) in published) ImportedHasDll[id] = hasDll;
    }

    /// <summary>The mods whose assembly can run in this start: the woven ones, and the imported ones with an assembly once runtime patching is on.</summary>
    internal static IEnumerable<string> CodeModIds =>
        Catalog.Keys.Concat(_runtimePatchAll == null ? [] : ImportedHasDll.Where(mod => mod.Value).Select(mod => mod.Key));

    /// <summary>The mod whose own assembly <paramref name="assembly"/> is: a woven mod's registered one, or an imported mod's DLL loaded from its folder.</summary>
    internal static string? CodeModOf(Assembly assembly)
    {
        foreach (var (id, woven) in Assemblies)
            if (woven == assembly) return id;
        return assembly.Location is { Length: > 0 } file && IsImportedCode(file) ? ModOfFile(file) : null;
    }

    /// <summary>The Harmony version the game's own assembly refers to, as preparation recorded it in the catalog; null for none.</summary>
    public static Version? GameHarmony(string catalogJson)
    {
        using var document = JsonDocument.Parse(catalogJson);
        return document.RootElement.TryGetProperty("harmony", out var version) && version.ValueKind == JsonValueKind.String
            ? Version.Parse(version.GetString()!) : null;
    }

    /// <summary>
    /// Lets imported mods with code run: their assemblies load from the app's mods folder, <paramref name="loaded"/> sees
    /// each assembly loaded from that folder as it loads (a mod's by the game's loader, or a library a mod loads from its
    /// own folder), and <paramref name="patchAll"/> (Harmony's own PatchAll for a Harmony id) applies their patches. Mods are
    /// built against the game's Harmony, so this needs the app's to be the same version; otherwise those mods stay off, the
    /// game plays, and the reason is returned.
    /// </summary>
    public static string? UseRuntimePatching(Version? gameHarmony, Version harmony, Action<string, Assembly> patchAll, Action<Assembly> loaded)
    {
        if (!ModLaunchSettings.Enabled) throw new InvalidOperationException("Mods are off for this launch.");
        if (gameHarmony != harmony)
        {
            _runtimePatchAll = null;
            _unwovenRefusal = gameHarmony == null
                ? $"this build of the game does not name a Harmony version, and only mods built into the app can run (the app has Harmony {harmony})."
                : $"this build of the game uses Harmony {gameHarmony} and the app has Harmony {harmony}, so only mods built into the app can run.";
            return _unwovenRefusal;
        }
        _runtimePatchAll = patchAll;
        _runtimeLoaded = loaded;
        AppDomain.CurrentDomain.AssemblyLoad -= SeeLoadedAssembly;
        AppDomain.CurrentDomain.AssemblyLoad += SeeLoadedAssembly;
        return null;
    }

    // An assembly loaded from bytes has no location.
    private static void SeeLoadedAssembly(object? sender, AssemblyLoadEventArgs loaded)
    {
        if (loaded.LoadedAssembly.Location is { Length: > 0 } file && _runtimePatchAll != null && ModOfFile(file) != null) _runtimeLoaded(loaded.LoadedAssembly);
    }

    // The game's mod loader calls the methods below: src/STS2Mobile.GamePatcher redirects its calls to them.

    /// <summary>
    /// Replaces the executable path in the loader's folder scan. The loader looks for "mods" next to
    /// the executable, which on iOS is inside the read-only, signed app bundle; this answers with a
    /// path whose folder holds the app's own mods folder.
    /// </summary>
    public static string ModLoaderAnchor() =>
        !ModLaunchSettings.Enabled ? DisabledAnchor :
        Path.Combine(Path.GetDirectoryName(_modsDirectory ?? throw new InvalidOperationException("The mods folder was not prepared before the game started."))!, "app");

    /// <summary>
    /// Called first in the loader's manifest reader. The loader takes every .json file at any depth under the mods folder for a
    /// manifest and loads the DLL and pack beside it, so it may read only the manifests the app wrote for this start, at
    /// <c>mods/&lt;id&gt;/&lt;id&gt;.json</c>: what the app showed the player and what the game loads are then the same mods.
    /// </summary>
    public static bool ReadsManifest(string path)
    {
        if (!ModLaunchSettings.Enabled) return false;
        if (ModOfFile(path) is { } id && (Catalog.ContainsKey(id) || ImportedHasDll.ContainsKey(id)) && IsModFile(path, id, ".json")) return true;
        _log($"Not read as a mod manifest, since it is not one the app imported: {path}");
        return false;
    }

    /// <summary>Replaces the loader's "is the mod's DLL on disk" check: a woven mod, or the DLL of an imported mod with code.</summary>
    public static bool AssemblyFileExists(object fileIo, string path)
    {
        if (!ModLaunchSettings.Enabled) return false;
        if (Catalog.ContainsKey(IdFromAssemblyPath(path))) return true;
        if (IsImportedCode(path)) return File.Exists(path);
        _log($"Mod code at {path} is not loaded: " + UnloadedCodeReason);
        return false;
    }

    /// <summary>Replaces AssemblyLoadContext.GetLoadContext, which has no meaning for compiled-in code.</summary>
    public static AssemblyLoadContext LoadContext(Assembly unused) => AssemblyLoadContext.Default;

    /// <summary>Replaces LoadFromAssemblyPath: a woven mod's registered assembly, or the DLL of an imported mod with code.</summary>
    public static Assembly LoadFromAssemblyPath(AssemblyLoadContext unused, string path)
    {
        if (!ModLaunchSettings.Enabled) throw new InvalidOperationException("Mods are off for this launch.");
        string id = IdFromAssemblyPath(path);
        if (Assemblies.TryGetValue(id, out var assembly)) return assembly;
        if (IsImportedCode(path)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
        throw new NotSupportedException($"Mod {id}: " + UnloadedCodeReason);
    }

    /// <summary>Replaces <c>new Harmony(id)</c> in the game's loader and in woven mods.</summary>
    public static object CreatePatcher(string harmonyId) => harmonyId;

    /// <summary>Replaces <c>Harmony.PatchAll(assembly)</c>: an imported mod's assembly is patched by Harmony when runtime patching is on; a woven mod's patches are already in the game, so only confirm that.</summary>
    public static void PatchAll(object patcher, Assembly assembly)
    {
        if (!ModLaunchSettings.Enabled) throw new InvalidOperationException("Mods are off for this launch.");
        var mark = assembly.GetCustomAttribute<WovenModAttribute>();
        if (mark == null && _runtimePatchAll != null)
        {
            _runtimePatchAll((string)patcher, assembly);
            return;
        }
        if (mark == null) throw new NotSupportedException($"{assembly.GetName().Name}: {_unwovenRefusal}");
        if (!Assemblies.TryGetValue(mark.ModId, out var registered) || registered != assembly)
            throw new NotSupportedException($"{assembly.GetName().Name}: it is marked as mod {mark.ModId}, but it is not the assembly built into the app for that mod.");
        _log($"Mod {mark.ModId} ({patcher}): {mark.Patches} patches are already woven into the game.");
    }

    /// <summary>The mod whose folder in the app's mods folder holds <paramref name="path"/>, or null.</summary>
    public static string? ModOfFile(string path)
    {
        if (_modsDirectory == null) return null;
        string folder = WithoutPrivate(_modsDirectory) + Path.DirectorySeparatorChar, file = WithoutPrivate(Path.GetFullPath(path));
        if (!file.StartsWith(folder, StringComparison.Ordinal)) return null;
        int end = file.IndexOf(Path.DirectorySeparatorChar, folder.Length);
        return end > folder.Length ? file[folder.Length..end] : null;
    }

    private static string UnloadedCodeReason =>
        _runtimePatchAll == null ? _unwovenRefusal : "it is not the code of a mod imported in the app.";

    private static bool IsImportedCode(string path) =>
        _runtimePatchAll != null && ModOfFile(path) is { } id && ImportedHasDll.GetValueOrDefault(id) && IsModFile(path, id, ".dll");

    private static bool IsModFile(string path, string id, string extension) =>
        WithoutPrivate(Path.GetFullPath(path)) == Path.Combine(WithoutPrivate(_modsDirectory!), id, id + extension);

    // iOS gives the data folder as /var/..., and the runtime names a loaded file by its real path, /private/var/...
    private static string WithoutPrivate(string path) => path.StartsWith("/private/", StringComparison.Ordinal) ? path[8..] : path;

    private static string IdFromAssemblyPath(string path) => Path.GetFileNameWithoutExtension(path);

    private static string RequireSha(string? value, string id) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit) ? value.ToLowerInvariant() : throw new InvalidDataException("Invalid hash for built-in mod " + id);
}
