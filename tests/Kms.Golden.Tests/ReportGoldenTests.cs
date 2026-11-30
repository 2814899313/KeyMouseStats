using Avalonia;
using Kms.App.Reports;
using Kms.App.Theming;
using Kms.Render.Theming;

namespace Kms.Golden.Tests;

/// <summary>报表窗 5 页整窗基线（940×640，默认主题）。</summary>
[Collection("page-golden")]
public sealed class ReportGoldenTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ReportTabs_MatchBaseline(int tab)
    {
        GoldenHarness.EnsureAvalonia();
        if (Application.Current is { } application)
        {
            ThemeManager.Apply(application, 0);
        }

        ThemeArtwork.CustomActive = false;
        ReportWindow report = new(GoldenFixture.LoadStats());
        report.SelectTab(tab);
        byte[] actual = GoldenHarness.CaptureWindow(report);
        GoldenHarness.AssertPng($"report-tab-{tab}", actual);
    }
}
