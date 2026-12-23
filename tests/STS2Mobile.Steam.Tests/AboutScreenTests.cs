using STS2Mobile.Launcher;

namespace STS2Mobile.Steam.Tests;

public sealed class AboutScreenTests
{
    [Fact]
    public void NoticesFollowThirdPartyNoticesInOrder()
    {
        string notices = File.ReadAllText(Path.Combine(FindRoot(), "THIRD_PARTY_NOTICES.md"));

        int from = 0;
        foreach (var (component, _) in AboutScreen.Notices)
        {
            string name = component.Split(' ', ',', '(')[0];
            int at = notices.IndexOf(name, from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"'{component}' is not in THIRD_PARTY_NOTICES.md after the previous entry.");
            from = at + name.Length;
        }
    }

    [Fact]
    public void StatusIncludesVersionWhenKnown()
    {
        Assert.StartsWith("STS2 Mobile 1.4.0 (build 42)\n", AboutScreen.Status(("1.4.0", "42")));
        Assert.StartsWith("STS2 Mobile 1.5.0\n", AboutScreen.Status(("1.5.0", "1.5.0")));
        Assert.StartsWith("STS2 Mobile\n", AboutScreen.Status(null));
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "STS2Mobile.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("STS2Mobile.slnx not found above the test output.");
    }
}
