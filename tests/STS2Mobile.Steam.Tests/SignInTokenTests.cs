using STS2Mobile.Steam.Connection;

namespace STS2Mobile.Steam.Tests;

// The token a Steam connection signs in with: kept for reconnects, or, in a launch with code mods and Steam multiplayer, dropped when
// the one sign-in ends and never read again, so a mod finds no token in the connection and cannot make it read one.
public sealed class SignInTokenTests
{
    private int _reads;

    private string Read() => "refresh-token-" + ++_reads;

    [Fact]
    public void AConnectionThatSignsInOnceNeverReadsTheTokenAgain()
    {
        var token = new SignInToken(Read, signInOnce: true);
        Assert.False(token.InHand);
        Assert.Equal("refresh-token-1", token.Get());
        Assert.Equal("refresh-token-1", token.Get());
        token.SignInEnded();
        Assert.False(token.InHand);
        Assert.Throws<SteamSignInEndedException>(token.Get);
        Assert.False(token.InHand);
        Assert.Equal(1, _reads);
    }

    [Fact]
    public void ASignInThatEndedBeforeTheTokenWasReadStillEndsIt()
    {
        var token = new SignInToken(Read, signInOnce: true);
        token.SignInEnded();
        Assert.Throws<SteamSignInEndedException>(token.Get);
        Assert.Equal(0, _reads);
    }

    [Fact]
    public void AKeepingConnectionReadsTheTokenOnceForItsReconnects()
    {
        var token = new SignInToken(Read, signInOnce: false);
        token.Get();
        token.SignInEnded();
        Assert.True(token.InHand);
        Assert.Equal("refresh-token-1", token.Get());
        Assert.Equal(1, _reads);
    }

    [Fact]
    public void ATokenThePlayerDidNotUnlockIsAskedForAgainNextTime()
    {
        bool declined = true;
        var token = new SignInToken(() => declined ? throw new InvalidOperationException("Cancelled") : "refresh-token", signInOnce: true);
        Assert.Throws<InvalidOperationException>(token.Get);
        declined = false;
        Assert.Equal("refresh-token", token.Get());
    }
}
