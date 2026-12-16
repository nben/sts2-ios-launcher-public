namespace STS2Mobile.Platform.Tests;

public sealed class UnlockAllRequestTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("unlock-all-").FullName;
    private string Launcher => Path.Combine(_root, "launcher");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AQueuedRequestIsTakenOnce()
    {
        Assert.False(UnlockAllRequest.IsQueued(Launcher));
        Assert.False(UnlockAllRequest.Take(Launcher));

        UnlockAllRequest.Queue(Launcher);
        Assert.True(UnlockAllRequest.IsQueued(Launcher));
        Assert.True(UnlockAllRequest.Take(Launcher));
        Assert.False(UnlockAllRequest.IsQueued(Launcher));
        Assert.False(UnlockAllRequest.Take(Launcher));
    }

    [Fact]
    public void ACancelledRequestIsNeverTaken()
    {
        UnlockAllRequest.Queue(Launcher);
        UnlockAllRequest.Cancel(Launcher);
        UnlockAllRequest.Cancel(Launcher);
        Assert.False(UnlockAllRequest.Take(Launcher));
    }
}
