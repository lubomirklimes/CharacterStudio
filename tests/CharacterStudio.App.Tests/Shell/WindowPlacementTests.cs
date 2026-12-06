using System.Windows;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The Start window's sizing policy with explicit working areas (pixels) and scales: centered, and reduced to the working area in
/// each direction where the requested size does not fit, independent of the display the tests run on.</summary>
public sealed class WindowPlacementTests
{
    [Theory]
    // a large monitor at 125 %: the Start window's own 1180 × 790 DIPs, centered
    [InlineData(0, 0, 2560, 1380, 1180, 790, 1.25, 542, 196, 1475, 988)]
    // 1920 × 1080 at 100 % with a 40 px taskbar
    [InlineData(0, 0, 1920, 1040, 1180, 790, 1.0, 370, 125, 1180, 790)]
    // 1024 × 768 at 100 % (a CI runner's desktop): reduced to the whole working area
    [InlineData(0, 0, 1024, 728, 1180, 790, 1.0, 0, 0, 1024, 728)]
    // 1366 × 768 at 125 %: both directions reduced
    [InlineData(0, 0, 1366, 728, 1180, 790, 1.25, 0, 0, 1366, 728)]
    // only the height does not fit: the width is kept and centered
    [InlineData(0, 0, 1600, 700, 1180, 790, 1.0, 210, 0, 1180, 700)]
    // a second monitor right of the first, at 150 %, with its working area below a top taskbar
    [InlineData(1920, 48, 2560, 1392, 820, 600, 1.5, 2585, 294, 1230, 900)]
    public void TheWindowIsCenteredAndReducedToTheWorkingArea(int areaX, int areaY, int areaWidth, int areaHeight, double width, double height, double scale,
        int x, int y, int expectedWidth, int expectedHeight)
    {
        var bounds = WindowPlacement.Centered(new Int32Rect(areaX, areaY, areaWidth, areaHeight), width, height, scale);
        Assert.Equal(new Int32Rect(x, y, expectedWidth, expectedHeight), bounds);
        // never outside the working area
        Assert.True(bounds.X >= areaX && bounds.Y >= areaY && bounds.X + bounds.Width <= areaX + areaWidth && bounds.Y + bounds.Height <= areaY + areaHeight);
    }
}
