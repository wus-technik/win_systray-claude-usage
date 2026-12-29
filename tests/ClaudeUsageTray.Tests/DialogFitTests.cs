using ClaudeUsageTray.Core;
using Xunit;

namespace ClaudeUsageTray.Tests;

public class DialogFitTests
{
    [Theory]
    [InlineData(300, 100, 800, 300)] // room to spare: the content's own height
    [InlineData(700, 100, 800, 700)] // exact fit: not one pixel is taken
    [InlineData(701, 100, 800, 700)] // one over: capped
    [InlineData(1200, 100, 560, 460)]
    [InlineData(300, 100, 100, 0)]   // the chrome alone fills the screen
    [InlineData(300, 100, 40, 0)]    // never negative
    public void Height_CapsTheContentToWhatTheChromeLeaves(int content, int chrome, int available, int expected)
        => Assert.Equal(expected, DialogFit.Height(content, chrome, available));

    [Theory]
    [InlineData(200, 400, 0, 1000, 200)]     // already inside: stays
    [InlineData(600, 400, 0, 1000, 600)]     // touching the far edge: stays
    [InlineData(700, 400, 0, 1000, 600)]     // past the far edge: pulled back
    [InlineData(-50, 400, 0, 1000, 0)]       // before the near edge
    [InlineData(100, 400, -1080, 1080, -400)] // a screen left of or above the primary
    [InlineData(300, 1200, 40, 1000, 40)]    // longer than the area: its start stays reachable
    public void Position_KeepsASpanInsideTheArea(int start, int length, int areaStart, int areaLength, int expected)
        => Assert.Equal(expected, DialogFit.Position(start, length, areaStart, areaLength));
}
