using STS2Mobile.Platform;
using Xunit;

namespace STS2Mobile.Platform.Tests;

public class TouchCardMathTests
{
    [Theory]
    [InlineData(0f, 0.08, true)]
    [InlineData(20f, 0.3, true)]
    [InlineData(5f, 0.45, true)]
    [InlineData(5f, 0.499, true)]
    [InlineData(5f, 0.5, false)]
    [InlineData(40f, 0.1, false)]
    [InlineData(5f, 0.6, false)]
    public void TapIsShortAndStill(float moved, double seconds, bool expected) =>
        Assert.Equal(expected, TouchCardMath.IsTap(moved, seconds));

    [Theory]
    [InlineData(0f, 0.6, true)]
    [InlineData(10f, 0.5, true)]
    [InlineData(10f, 0.499, false)]
    [InlineData(10f, 0.3, false)]
    [InlineData(60f, 1.0, false)]
    public void LongPressIsStillAndHeld(float moved, double seconds, bool expected) =>
        Assert.Equal(expected, TouchCardMath.IsLongPress(moved, seconds));

    [Fact]
    public void EveryStillTouchIsEitherATapOrALongPress()
    {
        for (int ms = 0; ms <= 1200; ms += 10)
        {
            double seconds = ms / 1000.0;
            bool tap = TouchCardMath.IsTap(0f, seconds);
            bool longPress = TouchCardMath.IsLongPress(0f, seconds);
            Assert.NotEqual(tap, longPress);
        }
    }
}
