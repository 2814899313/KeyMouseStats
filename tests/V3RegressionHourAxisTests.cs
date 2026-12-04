using System;
using System.Globalization;
using KeyMouseStats;

internal static class V3RegressionHourAxisTests
{
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) throw new Exception(what);
    }

    private static void Run()
    {
        long[] maxima = { 10, 30, 60, 240, 600, 3600, 86400 };
        double[] expectedSteps = { 1, 1, 1, 2, 3, 20, 400 };
        for (int i = 0; i < maxima.Length; i++)
        {
            double dmax, stepY;
            Dashboard.ComputeHourBarAxis(maxima[i], 2, out dmax, out stepY);
            Check(stepY >= 1 && stepY == Math.Floor(stepY), "minute step is an integer >= 1 for max=" + maxima[i]);
            Check(Math.Abs(stepY - expectedSteps[i]) < 1e-9, "minute-scale step for max=" + maxima[i]);
            Check(Math.Abs(dmax - stepY * 4 * 60) < 1e-9, "four grid divisions match seconds for max=" + maxima[i]);
            Check(dmax >= maxima[i], "axis covers peak for max=" + maxima[i]);
            for (int tick = 0; tick <= 4; tick++)
            {
                string label = Dashboard.HourBarAxisLabel(2, stepY * tick);
                double parsed;
                Check(label.IndexOf('.') < 0 && double.TryParse(label, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out parsed) && parsed == stepY * tick,
                    "minute tick is rendered as an integer for max=" + maxima[i] + ", tick=" + tick);
            }
        }

        // 最低分钟步长把 30 秒峰值放在 240 秒轴顶的 12.5%;这是当前的刻意取舍。
        double shortTop, shortStep;
        Dashboard.ComputeHourBarAxis(30, 2, out shortTop, out shortStep);
        Check(shortTop == 240 && Math.Abs(30 / shortTop - 0.125) < 1e-9,
            "sub-minute peaks retain the current 12.5% height tradeoff");

        foreach (long maximum in maxima)
        {
            double actualTop, actualStep, expectedTop, expectedStep;
            Dashboard.ComputeHourBarAxis(maximum, 0, out actualTop, out actualStep);
            AxisScale.Nice(maximum, 4, true, out expectedTop, out expectedStep);
            Check(actualTop == expectedTop && actualStep == expectedStep,
                "non-duration axis still uses seconds/count Nice behavior for max=" + maximum);
            Check(Dashboard.HourBarAxisLabel(0, actualStep) == AxisScale.Label(actualStep),
                "non-duration label still uses AxisScale.Label for max=" + maximum);
        }
        Console.WriteLine("V3RegressionHourAxisTests: " + checks + " checks passed");
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("V3RegressionHourAxisTests", Run);
    }
}
