using Avalonia;
using Kms.App.Platform;

namespace Kms.Golden.Tests;

public sealed class OverlayPlacementTests
{
    [Fact]
    public void Clamp_UsesPhysicalWindowSizeOnHighDpi()
    {
        PixelRect workingArea = new(-1920, 0, 1920, 2160);
        PixelSize physicalSize = new(496, 432); // 248×216 DIP at 200%.

        PixelPoint result = OverlayPlacement.Clamp(
            new PixelPoint(0, 2000),
            physicalSize,
            workingArea);

        Assert.Equal(new PixelPoint(-496, 1728), result);
    }

    [Fact]
    public void Clamp_PreservesNegativeMonitorCoordinates()
    {
        PixelRect workingArea = new(-2560, -120, 2560, 1440);

        PixelPoint result = OverlayPlacement.Clamp(
            new PixelPoint(-3000, -500),
            new PixelSize(320, 180),
            workingArea);

        Assert.Equal(new PixelPoint(-2560, -120), result);
    }

    [Fact]
    public void Clamp_WhenOverlayIsLargerThanArea_AnchorsToAreaOrigin()
    {
        PixelRect workingArea = new(100, 200, 300, 180);

        PixelPoint result = OverlayPlacement.Clamp(
            new PixelPoint(500, 500),
            new PixelSize(420, 240),
            workingArea);

        Assert.Equal(new PixelPoint(100, 200), result);
    }
}
