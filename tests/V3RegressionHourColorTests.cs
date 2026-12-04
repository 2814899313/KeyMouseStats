using System;
using System.Drawing;
using KeyMouseStats;

internal static class V3RegressionHourColorTests
{
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) throw new Exception(what);
    }

    private static void Run()
    {
        int[] hourMetrics = { 2, 1, 0 }; // Active duration, clicks, keystrokes.
        string[] names = { "DataActive", "DataObservedIdle", "InteractionSelected" };
        // Built-in theme IDs are ArtTheme.All indices, as used by ArtTheme.Current.
        for (int themeId = 0; themeId < ArtTheme.All.Length; themeId++)
        {
            InsightSemanticColors palette = InsightSemanticColors.Build(ArtTheme.All[themeId], themeId);
            for (int i = 0; i < hourMetrics.Length; i++)
            {
                string context = "theme " + themeId + " (" + ArtTheme.All[themeId].Name + ") / " + names[i];
                int hourMetric = hourMetrics[i];
                Color low = Dashboard.HourBarLowInk(palette);
                Check(low.A == 255, context + " gradient start is opaque");
                Color faint = Dashboard.HourBarColor(palette, hourMetric, 5, 100, low, false);
                Color middle = Dashboard.HourBarColor(palette, hourMetric, 50, 100, low, false);
                Color peak = Dashboard.HourBarColor(palette, hourMetric, 100, 100, low, false);
                // RGB distance from Card measures prominence regardless of brightness direction.
                double faintDistance = ColorContrast.Distance(faint, palette.Card);
                double middleDistance = ColorContrast.Distance(middle, palette.Card);
                double peakDistance = ColorContrast.Distance(peak, palette.Card);
                Check(middleDistance > faintDistance, context + " distance from Card rises from frac=.05 to .5");
                Check(peakDistance > middleDistance, context + " distance from Card rises from frac=.5 to 1");
                Color zero = Dashboard.HourBarColor(palette, hourMetric, 0, 100, low, false);
                Check(zero.A < 255, context + " zero-value bar remains translucent");
            }
        }
        Console.WriteLine("V3RegressionHourColorTests: " + checks + " checks passed");
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("V3RegressionHourColorTests", Run);
    }
}
