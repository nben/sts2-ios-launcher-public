namespace STS2Mobile.Platform.Tests;

public class BuiltInModsTests
{
    [Fact]
    public void EmptyCatalogHasNoMods() => Assert.Empty(BuiltInMods.ParseCatalog("{\"mods\": []}"));

    [Fact]
    public void CatalogNamesTheGamesHarmonyVersionOrNone()
    {
        Assert.Equal(new Version(2, 4, 2, 0), BuiltInMods.GameHarmony("{\"mods\": [], \"harmony\": \"2.4.2.0\"}"));
        Assert.Null(BuiltInMods.GameHarmony("{\"mods\": [], \"harmony\": null}"));
        Assert.Null(BuiltInMods.GameHarmony("{\"mods\": []}"));
    }
}
