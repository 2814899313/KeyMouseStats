using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using KeyMouseStats.Tests;

internal static class TestProcessRunnerTests
{
    private static int _checks;
    private static void Check(bool value, string message)
    { if (!value) throw new Exception(message); _checks++; }

    private static void Main(string[] args)
    {
        if (args.Length != 0) { Probe(args); return; }
        Environment.ExitCode = TestDiagnostics.Run("TestProcessRunnerTests", Run);
    }

    private static void Probe(string[] args)
    {
        string root = Path.GetTempPath();
        if (args[0] == "--sleeper") { Thread.Sleep(30000); return; }
        File.WriteAllText(args[1], root);
        Directory.CreateDirectory(Path.Combine(root, "nested"));
        File.WriteAllText(Path.Combine(root, "nested", "residue.txt"), "test");
        if (args[0] == "--failure") { File.WriteAllText(Path.Combine(root, "failure.log"), "expected failure diagnostics"); Environment.ExitCode = 7; return; }
        if (args[0] == "--timeout") { Thread.Sleep(30000); return; }
        if (args[0] == "--descendant")
        {
            ProcessStartInfo info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--sleeper");
            info.UseShellExecute = false; info.CreateNoWindow = true;
            using (Process child = Process.Start(info)) File.WriteAllText(args[2], child.Id.ToString());
        }
        if (args[0] == "--budget")
        {
            using (FileStream file = File.Create(Path.Combine(root, "budget.bin"))) file.SetLength(4097);
        }
        if (args[0] == "--locked")
        {
            // Keep the handle open until process exit, like the native DLL loader.
            FileStream held = File.Open(Path.Combine(root, "locked.bin"), FileMode.Create, FileAccess.Write, FileShare.None);
            GC.KeepAlive(held);
        }
    }

    private static void Run()
    {
        string runner = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kms_test_runner.exe");
        string self = Process.GetCurrentProcess().MainModule.FileName;
        string reportRoot = Path.Combine(Path.GetTempPath(), "runner-probes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportRoot);
        try
        {
            foreach (string mode in new string[] { "success", "locked", "failure", "timeout", "descendant", "budget" })
            {
                string marker = Path.Combine(reportRoot, mode + ".txt"), pidFile = marker + ".pid";
                ProcessStartInfo info = new ProcessStartInfo(runner,
                    "\"" + self + "\" " + (mode == "timeout" ? "1" : "10") + " --" + mode + " \"" + marker + "\" \"" + pidFile + "\"");
                info.UseShellExecute = false;
                if (mode == "budget") info.EnvironmentVariables["KMS_TEST_TEMP_MAX_BYTES"] = "4096";
                using (Process process = Process.Start(info))
                {
                    bool done = process.WaitForExit(15000);
                    if (!done) process.Kill();
                    Check(done, mode + " runner respects its deadline");
                    int expected = mode == "failure" ? 7 : mode == "timeout" || mode == "descendant" || mode == "budget" ? 1 : 0;
                    Check(process.ExitCode == expected, mode + " exit code is preserved or failed by the guard");
                }
                Check(File.Exists(marker), mode + " probe reached the child");
                string temp = File.ReadAllText(marker);
                Check(!Directory.Exists(temp), mode + " child TEMP was removed after process exit");
                if (mode == "failure")
                {
                    string diagnostics = Path.Combine(Path.GetDirectoryName(self), "test-diagnostics");
                    Check(Directory.GetFiles(diagnostics, "failure.log", SearchOption.AllDirectories).Length > 0,
                        "failure diagnostics survive TEMP cleanup");
                }
                if (File.Exists(pidFile))
                {
                    int pid = int.Parse(File.ReadAllText(pidFile));
                    bool alive;
                    try { using (Process child = Process.GetProcessById(pid)) alive = !child.HasExited; }
                    catch (ArgumentException) { alive = false; }
                    Check(!alive, "orphan descendant was terminated with the job");
                }
            }
        }
        finally { Directory.Delete(reportRoot, true); }
        Console.WriteLine("TestProcessRunnerTests: " + _checks + " checks");
    }
}
