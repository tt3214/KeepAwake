using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace KeepAwake.Core
{
    public enum Mode { UntilStopped, ForDuration, UntilProgramCloses }

    /// <summary>One "keep awake" period. Pure logic: the clock is passed in, so it can be unit tested.</summary>
    public sealed class Session
    {
        public Mode Mode { get; private set; }
        public DateTime StartedUtc { get; private set; }
        public DateTime? EndsUtc { get; private set; }
        public int? ProcessId { get; private set; }
        public string ProgramName { get; private set; }
        public bool KeepScreenOn { get; private set; }

        public static Session UntilStopped(DateTime nowUtc, bool screen) =>
            new Session { Mode = Mode.UntilStopped, StartedUtc = nowUtc, KeepScreenOn = screen };

        public static Session ForDuration(DateTime nowUtc, TimeSpan duration, bool screen)
        {
            if (duration <= TimeSpan.Zero || duration > TimeSpan.FromDays(7)) throw new ArgumentOutOfRangeException(nameof(duration));
            return new Session { Mode = Mode.ForDuration, StartedUtc = nowUtc, EndsUtc = nowUtc + duration, KeepScreenOn = screen };
        }

        public static Session UntilProgramCloses(DateTime nowUtc, int processId, string programName, bool screen) =>
            new Session { Mode = Mode.UntilProgramCloses, StartedUtc = nowUtc, ProcessId = processId, ProgramName = programName, KeepScreenOn = screen };

        /// <summary>True when the session should end now. <paramref name="programRunning"/> is only used for UntilProgramCloses.</summary>
        public bool IsOver(DateTime nowUtc, bool programRunning)
        {
            switch (Mode)
            {
                case Mode.ForDuration: return nowUtc >= EndsUtc.Value;
                case Mode.UntilProgramCloses: return !programRunning;
                default: return false;
            }
        }

        /// <summary>The main status line, e.g. "Keeping this PC awake for 1 h 23 min more".</summary>
        public string Describe(DateTime nowUtc)
        {
            switch (Mode)
            {
                case Mode.ForDuration:
                    return "Keeping this PC awake for " + FormatRemaining(EndsUtc.Value - nowUtc) + " more";
                case Mode.UntilProgramCloses:
                    return "Keeping this PC awake until " + ProgramName + " closes";
                default:
                    return "Keeping this PC awake until you stop it";
            }
        }

        /// <summary>"Until 14:30" for timed sessions, in local time.</summary>
        public string EndsAtText(TimeZoneInfo zone = null) =>
            EndsUtc == null ? null : "Until " + TimeZoneInfo.ConvertTimeFromUtc(EndsUtc.Value, zone ?? TimeZoneInfo.Local).ToString("t", CultureInfo.CurrentCulture);

        public static string FormatRemaining(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            var minutes = (int)Math.Ceiling(t.TotalMinutes);
            if (minutes < 1) return "less than a minute";
            if (minutes < 60) return minutes + " min";
            var h = minutes / 60;
            var m = minutes % 60;
            return m == 0 ? h + " h" : h + " h " + m + " min";
        }

        public static string FormatElapsed(TimeSpan t)
        {
            var minutes = (int)Math.Floor(Math.Max(0, t.TotalMinutes));
            if (minutes < 1) return "less than a minute";
            return minutes < 60 ? minutes + " min" : minutes / 60 + " h " + minutes % 60 + " min";
        }

        public static bool ParseScreenArgument(string[] args) =>
            (args ?? new string[0]).Any(a => string.Equals(a, "--screen", StringComparison.OrdinalIgnoreCase));

        /// <summary>Reads "--minutes=N" (1 to 10080). Null when absent or invalid.</summary>
        public static TimeSpan? ParseMinutesArgument(string[] args)
        {
            var arg = (args ?? new string[0]).FirstOrDefault(a => a.StartsWith("--minutes=", StringComparison.OrdinalIgnoreCase));
            if (arg == null || !int.TryParse(arg.Substring(10), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
            return n >= 1 && n <= 7 * 24 * 60 ? TimeSpan.FromMinutes(n) : (TimeSpan?)null;
        }
    }

    /// <summary>Watches one program, by process id plus start time (ids are reused after a program exits).</summary>
    public sealed class ProgramWatch
    {
        private readonly int _pid;
        private readonly DateTime? _start;

        public ProgramWatch(int pid)
        {
            _pid = pid;
            _start = StartTimeOf(pid);
        }

        public bool IsRunning
        {
            get
            {
                try
                {
                    using (var p = System.Diagnostics.Process.GetProcessById(_pid))
                    {
                        if (p.HasExited) return false;
                        return _start == null || StartTimeOf(_pid) == _start;
                    }
                }
                catch (ArgumentException) { return false; } // no such process
                catch (InvalidOperationException) { return false; }
                catch (System.ComponentModel.Win32Exception) { return true; } // exists, but no access (e.g. an administrator program)
            }
        }

        private static DateTime? StartTimeOf(int pid)
        {
            try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) return p.StartTime; }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { return null; }
        }
    }

    /// <summary>
    /// Tells Windows not to sleep (and optionally not to turn the screen off) while this app runs.
    /// Windows removes the request automatically when the app exits, even if it crashes.
    /// Must be called from a thread that stays alive (the UI thread).
    /// </summary>
    public static class PowerRequest
    {
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;
        private const uint ES_CONTINUOUS = 0x80000000;

        public static bool Start(bool keepScreenOn) =>
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | (keepScreenOn ? ES_DISPLAY_REQUIRED : 0)) != 0;

        public static void Stop() => SetThreadExecutionState(ES_CONTINUOUS);

        /// <summary>Windows' combined state from all apps (for tests): (system kept awake, screen kept on).</summary>
        public static (bool System, bool Display)? QuerySystemState()
        {
            const int SystemExecutionState = 16;
            if (CallNtPowerInformation(SystemExecutionState, IntPtr.Zero, 0, out var state, 4) != 0) return null;
            return ((state & ES_SYSTEM_REQUIRED) != 0, (state & ES_DISPLAY_REQUIRED) != 0);
        }

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint flags);

        [DllImport("powrprof.dll")]
        private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out uint output, uint outputLength);
    }
}
