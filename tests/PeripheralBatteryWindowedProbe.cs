using System;
using KeyMouseStats;

// Compiled as a GUI executable to reproduce the real probe's lack of a console.
internal static class PeripheralBatteryWindowedProbe
{
    private static void Main()
    {
        try
        {
            BatteryProbeWorker.PrepareOutput();
            Console.WriteLine(BatteryProbeWorker.Encode(new BatteryDevice
            {
                Id = "test:windowed", Name = "电量输出测试", Kind = "mouse", Supported = true, Online = true,
                Last = new BatterySample { Level = 0, Charging = -1, UtcMs = BatteryAnalysis.NowMs }
            }));
            Console.Error.WriteLine("电量诊断测试");
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    }
}
