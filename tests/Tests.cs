using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using KeepAwake.Core;

namespace KeepAwake.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            var t0 = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

            Run("Until stopped never ends by itself", () =>
            {
                var s = Session.UntilStopped(t0, false);
                Assert(!s.IsOver(t0.AddDays(30), false) && s.EndsUtc == null && s.Describe(t0).EndsWith("until you stop it"));
            });
            Run("Timed session ends exactly at its end time", () =>
            {
                var s = Session.ForDuration(t0, TimeSpan.FromHours(1), true);
                Assert(!s.IsOver(t0.AddMinutes(59.9), true) && s.IsOver(t0.AddHours(1), true) && s.KeepScreenOn);
            });
            Run("Timed session describes the time left", () =>
            {
                var s = Session.ForDuration(t0, TimeSpan.FromMinutes(90), false);
                Assert(s.Describe(t0) == "Keeping this PC awake for 1 h 30 min more");
                Assert(s.Describe(t0.AddMinutes(89.5)) == "Keeping this PC awake for 1 min more");
                Assert(s.Describe(t0.AddMinutes(95)) == "Keeping this PC awake for less than a minute more");
            });
            Run("Invalid durations are rejected", () =>
            {
                Throws<ArgumentOutOfRangeException>(() => Session.ForDuration(t0, TimeSpan.Zero, false));
                Throws<ArgumentOutOfRangeException>(() => Session.ForDuration(t0, TimeSpan.FromDays(8), false));
            });
            Run("Program session ends when the program is gone", () =>
            {
                var s = Session.UntilProgramCloses(t0, 1234, "setup.exe", false);
                Assert(!s.IsOver(t0.AddHours(5), true) && s.IsOver(t0, false) && s.Describe(t0).Contains("setup.exe"));
            });
            Run("Remaining-time wording", () =>
            {
                Assert(Session.FormatRemaining(TimeSpan.FromSeconds(30)) == "1 min");
                Assert(Session.FormatRemaining(TimeSpan.Zero) == "less than a minute" && Session.FormatRemaining(TimeSpan.FromSeconds(-5)) == "less than a minute");
                Assert(Session.FormatRemaining(TimeSpan.FromMinutes(60)) == "1 h" && Session.FormatRemaining(TimeSpan.FromMinutes(61)) == "1 h 1 min");
            });
            Run("Elapsed wording", () =>
                Assert(Session.FormatElapsed(TimeSpan.FromSeconds(20)) == "less than a minute" && Session.FormatElapsed(TimeSpan.FromMinutes(75)) == "1 h 15 min"));
            Run("Ends-at text uses the given time zone", () =>
            {
                var s = Session.ForDuration(t0, TimeSpan.FromHours(2), false);
                Assert(s.EndsAtText(TimeZoneInfo.Utc).StartsWith("Until ") && Session.UntilStopped(t0, false).EndsAtText() == null);
            });
            Run("--minutes argument", () =>
            {
                Assert(Session.ParseMinutesArgument(new[] { "--minutes=45" }) == TimeSpan.FromMinutes(45));
                Assert(Session.ParseMinutesArgument(new[] { "--MINUTES=10080" }) == TimeSpan.FromDays(7));
                Assert(Session.ParseMinutesArgument(new[] { "--minutes=0" }) == null && Session.ParseMinutesArgument(new[] { "--minutes=-5" }) == null);
                Assert(Session.ParseMinutesArgument(new[] { "--minutes=abc" }) == null && Session.ParseMinutesArgument(null) == null);
                Assert(Session.ParseMinutesArgument(new[] { "--minutes=10081" }) == null);
            });

            Run("--screen argument", () =>
                Assert(Session.ParseScreenArgument(new[] { "--minutes=5", "--SCREEN" }) && !Session.ParseScreenArgument(new[] { "--minutes=5" }) && !Session.ParseScreenArgument(null)));
            Run("ProgramWatch: a process id that does not exist is not running", () =>
                Assert(!new ProgramWatch(int.MaxValue - 7).IsRunning));
            Run("ProgramWatch: follows a real program until it exits", () =>
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    System.IO.Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                var watch = new ProgramWatch(p.Id);
                Assert(watch.IsRunning, "should be running");
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Assert(!watch.IsRunning, "should have stopped");
            });

            if (args.Contains("--live"))
            {
                Run("LIVE: Windows sees the request while it is active, and not after Stop", () =>
                {
                    var before = PowerRequest.QuerySystemState();
                    Assert(before != null, "state not readable");
                    Assert(PowerRequest.Start(keepScreenOn: true));
                    Thread.Sleep(200);
                    var during = PowerRequest.QuerySystemState().Value;
                    PowerRequest.Stop();
                    Thread.Sleep(200);
                    var after = PowerRequest.QuerySystemState().Value;
                    Console.WriteLine($"    before: system={before.Value.System} display={before.Value.Display}; during: system={during.System} display={during.Display}; after: system={after.System} display={after.Display}");
                    Assert(during.System && during.Display, "request not visible");
                    Assert(after.System == before.Value.System && after.Display == before.Value.Display, "request not removed");
                });
                Run("LIVE: Windows removes the request when the thread holding it ends (crash safety)", () =>
                {
                    var before = PowerRequest.QuerySystemState().Value;
                    // Uses the screen flag: another program on the test PC already holds the system flag.
                    Assert(!before.Display, "screen flag already held by another program; cannot test");
                    var t = new Thread(() => { PowerRequest.Start(true); Thread.Sleep(300); });
                    t.Start();
                    Thread.Sleep(150);
                    var during = PowerRequest.QuerySystemState().Value;
                    t.Join();
                    Thread.Sleep(300);
                    var after = PowerRequest.QuerySystemState().Value;
                    Console.WriteLine($"    during: display={during.Display}; after thread ended: display={after.Display}");
                    Assert(during.Display && !after.Display);
                });
            }

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }

        private static void Throws<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T) { return; }
            throw new Exception("expected " + typeof(T).Name);
        }
    }
}
