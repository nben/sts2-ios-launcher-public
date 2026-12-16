using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using STS2Mobile.GamePatcher;

namespace STS2Mobile.GamePatcher.Tests;

/// <summary>A fact about the real game. Skipped where this Mac has no install of a tested version.</summary>
public sealed class InstalledGameFactAttribute : FactAttribute
{
    public InstalledGameFactAttribute()
    {
        if (InstalledGame.Data == null) Skip = "No install of a tested game version on this Mac.";
    }
}

internal static class InstalledGame
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("STS2_GAME_DATA") ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library/Application Support/Steam/steamapps/common/Slay the Spire 2/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_arm64");

    /// <summary>The tested version in <see cref="Data"/>.</summary>
    public static readonly GameProfile? Profile = File.Exists(Path.Combine(Folder, GameProfile.GameAssembly))
        ? GameProfile.ForAssembly(Sha(Path.Combine(Folder, GameProfile.GameAssembly)))
        : null;

    /// <summary><c>STS2_GAME_DATA</c> or the Steam install's data folder, when its <c>sts2.dll</c> is a tested version's.</summary>
    public static string? Data => Profile == null ? null : Folder;

    public static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>The app's preparation as a build without built-in mods makes it, whatever <c>mods/builtin.json</c> lists.</summary>
    public static GameAssemblyPreparation WithoutBuiltIns(string game, bool includeImportedMods = true) =>
        GameAssemblyPreparation.ForApp(game, includeImportedMods, _ => [], new HashSet<string>());
}

/// <summary>
/// The app's preparation on each tested version, pinned to its output. Update a pin when a patch changes on purpose, and only
/// after a fight on the phone: nothing else tells whether the new assembly plays.
/// </summary>
public sealed class InstalledGameTests : IDisposable
{
    /// <summary>
    /// By version: the patched assembly with no mods, and the same with the launcher's mods switch on and no mods (the first
    /// plus the mods agreement).
    /// </summary>
    private static readonly Dictionary<string, (string Plain, string ModsOn)> Pins = new()
    {
        ["0.115.0"] = ("a6c5cdf8e5cecc51030991c451f643d9431d8463c0594637ca7e3ca3cd930062", "673bb251c42912e2e6afcffbe74db28359ac57458034c9dc21e7269b22a92c5b"),
        ["0.111.1"] = ("a704fb9ee63ebd0910d406608b44097bb7b5b43ee8dc4b9c0474b1beedd57707", "01a8ac55790d034177386a3aab1aee365f877e6be91edfa0d42dde9b80fff445"),
    };

    internal static string PlayedSha256 => Pins[InstalledGame.Profile!.Version].Plain;
    internal static string ModsOnSha256 => Pins[InstalledGame.Profile!.Version].ModsOn;

    private readonly string _work = Directory.CreateTempSubdirectory("installed-game-").FullName;

    public void Dispose() => Directory.Delete(_work, recursive: true);

    private string GameFolderWithOnlyWhatThePhoneHas()
    {
        string game = Path.Combine(_work, "game");
        Directory.CreateDirectory(Path.Combine(game, GameFolder.Original));
        foreach (string name in InstalledGame.Profile!.Inputs.Keys) File.Copy(Path.Combine(InstalledGame.Data!, name), Path.Combine(game, GameFolder.Original, name));
        foreach (string name in InstalledGame.Profile.Unchanged.Keys) File.Copy(Path.Combine(InstalledGame.Data!, name), Path.Combine(game, name));
        return game;
    }

    [InstalledGameFact]
    public void TheAppsPreparationGivesTheMacPipelinesOutput()
    {
        string game = GameFolderWithOnlyWhatThePhoneHas();
        var result = InstalledGame.WithoutBuiltIns(game).Run();
        Assert.Equal(PreparationStatus.Prepared, result.Status);
        Assert.Equal(ModsOnSha256, result.OutputSha256);
        Assert.Equal(ModsOnSha256, InstalledGame.Sha(Path.Combine(game, GameProfile.GameAssembly)));
        Assert.Equal(PlayedSha256, InstalledGame.Sha(Path.Combine(game, "sts2.unmodded.dll")));
        string catalog = File.ReadAllText(Path.Combine(game, GameFolder.ModCatalog));
        Assert.Empty(STS2Mobile.Platform.BuiltInMods.ParseCatalog(catalog));
        Assert.Equal(new Version(2, 4, 2, 0), STS2Mobile.Platform.BuiltInMods.GameHarmony(catalog));
        Assert.Equal(PreparationStatus.Cached, InstalledGame.WithoutBuiltIns(game).Run().Status);
    }

    [InstalledGameFact]
    public void TheMacToolsInputFolderGivesTheSameBytes()
    {
        string output = Path.Combine(_work, "mac");
        Directory.CreateDirectory(output);
        GameAssemblyBuilder.Build(InstalledGame.Data!, [], output);
        Assert.Equal(PlayedSha256, InstalledGame.Sha(Path.Combine(output, GameProfile.GameAssembly)));
    }

    [InstalledGameFact]
    public void ModsOffIgnoresABrokenImportedModAndStillPreparesThePlainGame()
    {
        string game = GameFolderWithOnlyWhatThePhoneHas();
        string imported = Path.Combine(_work, "mod-inputs", "Broken");
        Directory.CreateDirectory(imported);
        File.WriteAllText(Path.Combine(imported, "Broken.json"), "{\"id\":\"Broken\",\"has_dll\":true}");
        Assert.Equal(PreparationStatus.Refused, InstalledGame.WithoutBuiltIns(game).Run().Status);
        Assert.Equal(PreparationStatus.Prepared, InstalledGame.WithoutBuiltIns(game, includeImportedMods: false).Run().Status);
        Assert.Equal(PlayedSha256, InstalledGame.Sha(Path.Combine(game, "sts2.unmodded.dll")));
        Assert.Equal(PreparationStatus.Cached, InstalledGame.WithoutBuiltIns(game, includeImportedMods: false).Run().Status);
        Assert.Equal(PreparationStatus.Refused, InstalledGame.WithoutBuiltIns(game).Run().Status);
        Assert.Equal(PlayedSha256, InstalledGame.Sha(Path.Combine(game, "sts2.unmodded.dll")));
    }

    /// <summary>Mono applies hot reload updates, how mods patch the game, only to an assembly built with optimizations off.</summary>
    [InstalledGameFact]
    public void OnlyTheModsOnAssemblyTakesHotReloadUpdates()
    {
        string output = Path.Combine(_work, "updatable");
        Directory.CreateDirectory(output);
        GameAssemblyBuilder.Build(InstalledGame.Data!, [], output, modsOn: true);
        Assert.Equal(0x102, DebuggingModes(Path.Combine(output, GameProfile.GameAssembly)));
        Assert.Equal(0x2, DebuggingModes(Path.Combine(output, "sts2.unmodded.dll")));
    }

    private static int DebuggingModes(string path)
    {
        using var file = new PEReader(File.OpenRead(path));
        var metadata = file.GetMetadataReader();
        var attribute = metadata.GetAssemblyDefinition().GetCustomAttributes().Select(metadata.GetCustomAttribute)
            .Single(a => metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)metadata.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent).Name) == "DebuggableAttribute");
        var value = metadata.GetBlobReader(attribute.Value);
        value.ReadUInt16(); // prolog
        return value.ReadInt32();
    }

    /// <summary>
    /// The interpreter aborts on a local declared as <c>valuetype System.Int32</c> (on Continue). A dump of Cecil's type
    /// names cannot tell that from <c>int32</c>, so this reads the signatures themselves.
    /// </summary>
    [InstalledGameFact]
    public void NoSignatureNamesAPrimitiveAsAValueType()
    {
        string output = Path.Combine(_work, "signatures");
        Directory.CreateDirectory(output);
        GameAssemblyBuilder.Build(InstalledGame.Data!, [], output);
        using var file = new PEReader(File.OpenRead(Path.Combine(output, GameProfile.GameAssembly)));
        var metadata = file.GetMetadataReader();
        var types = new SignatureNames();
        var found = new List<string>();
        void Look(string where, IEnumerable<string> names) => found.AddRange(names.Where(name => name.Contains("valuetype System.Int32")).Select(name => where + ": " + name));
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            string name = metadata.GetString(method.Name);
            var signature = method.DecodeSignature(types, null);
            Look(name, signature.ParameterTypes.Add(signature.ReturnType));
            if (method.RelativeVirtualAddress == 0) continue;
            var body = file.GetMethodBody(method.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil) Look(name, metadata.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(types, null));
        }
        Assert.Empty(found);
    }

    private sealed class SignatureNames : ISignatureTypeProvider<string, object?>
    {
        public string GetArrayType(string element, ArrayShape shape) => element + "[,]";
        public string GetByReferenceType(string element) => element + "&";
        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
        public string GetGenericInstantiation(string generic, ImmutableArray<string> arguments) => generic + "<" + string.Join(",", arguments) + ">";
        public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? context, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodified, bool isRequired) => unmodified;
        public string GetPinnedType(string element) => element;
        public string GetPointerType(string element) => element + "*";
        public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
        public string GetSZArrayType(string element) => element + "[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawKind) => reader.GetString(reader.GetTypeDefinition(handle).Name);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawKind)
        {
            var type = reader.GetTypeReference(handle);
            return (rawKind == 17 ? "valuetype " : "class ") + reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
        }
        public string GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, context);
    }
}

