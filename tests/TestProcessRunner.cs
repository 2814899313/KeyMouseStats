using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Parent process owns TEMP and the entire child job. DLLs are unlocked before
// cleanup, including when an assertion, timeout, descendant or Ctrl+C ends a run.
internal static class TestProcessRunner
{
    private const uint KillOnClose = 0x2000, ActiveProcessLimit = 8;
    private const long MaxTempBytes = 1024L * 1024 * 1024;
    private static volatile bool _cancelled;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint Priority, Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long UserTime, KernelTime, PeriodUserTime, PeriodKernelTime;
        public uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public short ShowWindow, ReservedSize;
        public IntPtr ReservedPointer, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(IntPtr job, int kind, out Accounting info, uint size, IntPtr returned);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr job, uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes,
        IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory,
        ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static uint Active(IntPtr job)
    {
        Accounting info;
        if (!QueryInformationJobObject(job, 1, out info, (uint)Marshal.SizeOf(typeof(Accounting)), IntPtr.Zero))
            throw new Win32Exception();
        return info.ActiveProcesses;
    }

    private static void CheckBudget(string root, long byteLimit)
    {
        long bytes = 0;
        int count = 0;
        Stack<string> pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count != 0)
        {
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(pending.Pop()); }
            catch (DirectoryNotFoundException) { continue; }
            // The test may remove one of its own directories during enumeration.
            catch (FileNotFoundException) { continue; }
            foreach (string entry in entries)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked path in test TEMP: " + entry);
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                else
                {
                    try { bytes += new FileInfo(entry).Length; }
                    catch (FileNotFoundException) { continue; }
                    catch (DirectoryNotFoundException) { continue; }
                }
                if (++count > 10000 || bytes > byteLimit) throw new IOException("Test TEMP exceeded 10,000 entries or " + byteLimit + " bytes: " + root);
            }
        }
    }

    // Standard Windows argv quoting, including arguments ending in a backslash.
    private static string Quote(string value)
    {
        StringBuilder result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') result.Append('\\', slashes * 2 + 1);
            else result.Append('\\', slashes);
            result.Append(c); slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    private static void SaveDiagnostics(string root, string executable)
    {
        if (!Directory.Exists(root)) return;
        string output = Path.Combine(Path.GetDirectoryName(executable), "test-diagnostics",
            Path.GetFileNameWithoutExtension(executable) + "-" + Guid.NewGuid().ToString("N"));
        Stack<string> pending = new Stack<string>(); pending.Push(root);
        long copied = 0; int visited = 0;
        while (pending.Count != 0 && visited < 10000)
        {
            foreach (string entry in Directory.GetFileSystemEntries(pending.Pop()))
            {
                if (++visited > 10000) break;
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0) { pending.Push(entry); continue; }
                if (!string.Equals(Path.GetExtension(entry), ".log", StringComparison.OrdinalIgnoreCase)) continue;
                long size = new FileInfo(entry).Length;
                if (size > 1024 * 1024 || copied + size > 10 * 1024 * 1024) continue;
                string target = Path.Combine(output, entry.Substring(root.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(entry, target); copied += size;
            }
        }
        if (Directory.Exists(output)) Console.Error.WriteLine("[TEST DIAGNOSTICS] " + output);
    }

    private static int Main(string[] args)
    {
        // SaveReliabilityTests deliberately leaves paths over MAX_PATH. The runner
        // must inspect and remove them with modern .NET Framework path handling.
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        if (args.Length < 2) { Console.Error.WriteLine("Usage: TestProcessRunner.exe <test.exe> <timeout-seconds> [arguments]"); return 2; }
        int timeout;
        if (!int.TryParse(args[1], out timeout) || timeout < 1 || timeout > 3600) return 2;
        // A smaller limit exercises the real limit path without allocating a GiB.
        // Environment configuration can only tighten the production ceiling.
        long byteLimit = MaxTempBytes, requestedLimit;
        string configuredLimit = Environment.GetEnvironmentVariable("KMS_TEST_TEMP_MAX_BYTES");
        if (!string.IsNullOrEmpty(configuredLimit))
        {
            if (!long.TryParse(configuredLimit, out requestedLimit) || requestedLimit < 1 || requestedLimit > MaxTempBytes) return 2;
            byteLimit = requestedLimit;
        }
        string executable = Path.GetFullPath(args[0]);
        string root = Path.Combine(Path.GetTempPath(), "kms-test-run-" + Guid.NewGuid().ToString("N"));
        string savedTemp = Environment.GetEnvironmentVariable("TEMP"), savedTmp = Environment.GetEnvironmentVariable("TMP");
        IntPtr job = IntPtr.Zero;
        ProcessInfo child = new ProcessInfo();
        int result = 1;
        ConsoleCancelEventHandler cancel = delegate(object sender, ConsoleCancelEventArgs error) { error.Cancel = true; _cancelled = true; };
        Console.CancelKeyPress += cancel;
        try
        {
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable("TEMP", root);
            Environment.SetEnvironmentVariable("TMP", root);
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new Win32Exception();
            ExtendedLimits limits = new ExtendedLimits();
            limits.Basic.Flags = KillOnClose | ActiveProcessLimit;
            limits.Basic.ActiveProcesses = 8;
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits)))) throw new Win32Exception();
            StartupInfo startup = new StartupInfo();
            startup.Size = Marshal.SizeOf(typeof(StartupInfo)); startup.Flags = 0x100;
            startup.Input = GetStdHandle(-10); startup.Output = GetStdHandle(-11); startup.Error = GetStdHandle(-12);
            StringBuilder command = new StringBuilder(Quote(executable));
            for (int i = 2; i < args.Length; i++) command.Append(' ').Append(Quote(args[i]));
            // Suspend before assigning the job: even a fast recursive child cannot
            // escape containment between Process.Start and AssignProcessToJobObject.
            if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true, 4,
                IntPtr.Zero, Environment.CurrentDirectory, ref startup, out child)) throw new Win32Exception();
            if (!AssignProcessToJobObject(job, child.Process)) throw new Win32Exception();
            if (ResumeThread(child.Thread) == uint.MaxValue) throw new Win32Exception();
            Stopwatch clock = Stopwatch.StartNew();
            while (WaitForSingleObject(child.Process, 250) == 258)
            {
                if (_cancelled) throw new OperationCanceledException("Test cancelled");
                if (clock.Elapsed.TotalSeconds >= timeout) throw new TimeoutException("Test exceeded " + timeout + " seconds");
                CheckBudget(root, byteLimit);
            }
            uint code;
            if (!GetExitCodeProcess(child.Process, out code)) throw new Win32Exception();
            result = unchecked((int)code);
            if (Active(job) != 0) throw new InvalidOperationException("Test exited with a live descendant process");
            CheckBudget(root, byteLimit);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("[TEST ISOLATION FAIL] " + Path.GetFileName(executable) + ": " + error.Message);
            result = 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            if (child.Process != IntPtr.Zero) TerminateProcess(child.Process, 1);
            if (job != IntPtr.Zero)
            {
                TerminateJobObject(job, 1);
                try
                {
                    Stopwatch drain = Stopwatch.StartNew();
                    while (Active(job) != 0 && drain.ElapsedMilliseconds < 5000) Thread.Sleep(25);
                    if (Active(job) != 0) result = 1;
                }
                catch (Exception error) { Console.Error.WriteLine("[JOB CLEANUP FAIL] " + error.Message); result = 1; }
                CloseHandle(job);
            }
            if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread);
            if (child.Process != IntPtr.Zero) CloseHandle(child.Process);
            Environment.SetEnvironmentVariable("TEMP", savedTemp);
            Environment.SetEnvironmentVariable("TMP", savedTmp);
            if (result != 0)
            {
                try { SaveDiagnostics(root, executable); }
                catch (Exception error) { Console.Error.WriteLine("[DIAGNOSTICS COPY FAIL] " + error.Message); }
            }
            bool removed = false;
            string cleanupError = "";
            string cleanupPath = root.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + root.Substring(2) : @"\\?\" + root;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (Directory.Exists(cleanupPath)) Directory.Delete(cleanupPath, true);
                    if (Directory.Exists(root)) throw new IOException("TEMP still exists after cleanup");
                    removed = true; break;
                }
                catch (IOException error) { cleanupError = error.Message; Thread.Sleep(100); }
                catch (UnauthorizedAccessException error) { cleanupError = error.Message; Thread.Sleep(100); }
            }
            if (!removed) { Console.Error.WriteLine("[TEMP CLEANUP FAIL] " + root + ": " + cleanupError); result = 1; }
        }
        return result;
    }
}
