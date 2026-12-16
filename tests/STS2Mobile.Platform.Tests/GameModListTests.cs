namespace STS2Mobile.Platform.Tests;

public sealed class GameModListTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("game-mod-list-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private void WriteSettings(string json)
    {
        string folder = Path.Combine(_root, "steam", "1");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, GameModList.SettingsFile), json);
    }

    [Fact]
    public void OnlyModsFolderEntriesTurnedOffAreOff()
    {
        WriteSettings("""
            {"mod_settings": {"mods_enabled": true, "mod_list": [
              {"id": "Off", "is_enabled": false, "source": "mods_directory"},
              {"id": "On", "is_enabled": true, "source": "mods_directory"},
              {"id": "WorkshopOff", "is_enabled": false, "source": "steam_workshop"}
            ]}}
            """);

        Assert.Equal(["Off"], GameModList.OffInGame(_root, "1"));
    }

    [Theory]
    [InlineData("{\"language\": \"eng\"}")]
    [InlineData("{not json")]
    public void SettingsWithoutAReadableListTurnNothingOff(string json)
    {
        WriteSettings(json);
        Assert.Empty(GameModList.OffInGame(_root, "1"));
    }

    [Fact]
    public void AnAccountWithoutSettingsTurnsNothingOff() => Assert.Empty(GameModList.OffInGame(_root, "2"));
}
