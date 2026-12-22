using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using KeepAwake.Core;
using WUH.Shared;

namespace KeepAwake.UI
{
    public sealed class MainForm : UtilityForm
    {
        private static readonly (string Text, TimeSpan? Duration, Mode Mode)[] Choices =
        {
            ("Until I stop it", null, Mode.UntilStopped),
            ("30 minutes", TimeSpan.FromMinutes(30), Mode.ForDuration),
            ("1 hour", TimeSpan.FromHours(1), Mode.ForDuration),
            ("2 hours", TimeSpan.FromHours(2), Mode.ForDuration),
            ("4 hours", TimeSpan.FromHours(4), Mode.ForDuration),
            ("8 hours", TimeSpan.FromHours(8), Mode.ForDuration),
            ("Until a program closes", null, Mode.UntilProgramCloses),
        };

        private readonly StatusPanel _status;
        private readonly ComboBox _duration;
        private readonly Label _programLabel;
        private readonly TableLayoutPanel _programRow;
        private readonly ComboBox _program;
        private readonly CheckBox _screen;
        private readonly Button _toggle;
        private readonly Timer _timer = new Timer { Interval = 1000 };
        private readonly NotifyIcon _tray;
        private readonly TimeSpan? _startMinutes;
        private readonly bool _startScreen;
        private Session _session;
        private ProgramWatch _watch;
        private bool _trayHintShown;

        public MainForm(string[] args) : base("Keep Awake", "Stops this PC from going to sleep, for as long as you choose.", 400)
        {
            _startMinutes = Session.ParseMinutesArgument(args);
            _startScreen = Session.ParseScreenArgument(args);

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, 0, 0, S(14));
            Root.Controls.Add(_status);

            Root.Controls.Add(FieldLabel("Keep awake"));
            _duration = Combo();
            foreach (var c in Choices) _duration.Items.Add(c.Text);
            _duration.SelectedIndex = 0;
            _duration.SelectedIndexChanged += (s, e) => { UpdateProgramRow(); ApplyChangeWhileRunning(); };
            Root.Controls.Add(_duration);

            _programLabel = FieldLabel("Program to wait for");
            Root.Controls.Add(_programLabel);
            _programRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, S(10)) };
            _program = Combo();
            _program.Width = ContentWidth - S(96);
            _program.Margin = Padding.Empty;
            _program.SelectedIndexChanged += (s, e) => ApplyChangeWhileRunning();
            var refresh = SecondaryButton("Refresh", 88);
            refresh.Margin = new Padding(S(8), 0, 0, 0);
            refresh.Click += (s, e) => LoadPrograms();
            _programRow.Controls.Add(_program, 0, 0);
            _programRow.Controls.Add(refresh, 1, 0);
            Root.Controls.Add(_programRow);

            _screen = Option("Keep the screen on as well");
            _screen.CheckedChanged += (s, e) => ApplyChangeWhileRunning();
            _screen.Margin = new Padding(0, S(2), 0, S(2));
            Root.Controls.Add(_screen);
            var screenHint = HintLabel("Without this, the screen can still turn off, but the PC keeps running (downloads, copies and installs continue).");
            screenHint.Margin = new Padding(S(20), 0, 0, S(16));
            Root.Controls.Add(screenHint);

            _toggle = PrimaryButton("Start", 120);
            var close = SecondaryButton("Close");
            _toggle.Click += (s, e) => { if (_session == null) StartSession(); else StopSession("Stopped."); };
            close.Click += (s, e) => Close();
            Root.Controls.Add(ButtonRow(close, _toggle));
            Root.Controls.Add(FooterLabel(
                "Version " + Version + "  ·  Minimise to keep it running in the notification area. When Keep Awake closes, " +
                "the PC sleeps normally again. Closing a laptop lid can still put it to sleep."));
            AcceptButton = _toggle;
            ActiveControl = _toggle;

            _tray = new NotifyIcon { Icon = LoadAppIcon(), Text = "Keep Awake", Visible = false };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show Keep Awake", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Stop and close", null, (s, e) => Close());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => RestoreFromTray();

            _timer.Tick += (s, e) => Tick();
            ShowIdle("Off: this PC sleeps as usual.");
            UpdateProgramRow();
        }

        private ComboBox Combo() => new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = ContentWidth,
            FlatStyle = Theme.IsDark ? FlatStyle.Flat : FlatStyle.System,
            BackColor = Theme.InputBackground,
            ForeColor = Theme.Text,
            Margin = new Padding(0, S(2), 0, S(10)),
        };

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_startMinutes != null)
            {
                _screen.Checked = _startScreen;
                SelectDuration(_startMinutes.Value);
                StartSession();
            }
        }

        /// <summary>A duration from --minutes that is not one of the listed choices, shown as an extra item.</summary>
        private TimeSpan? _customDuration;

        private Mode SelectedMode => _duration.SelectedIndex >= Choices.Length ? Mode.ForDuration : Choices[_duration.SelectedIndex].Mode;

        private TimeSpan SelectedDuration => _duration.SelectedIndex >= Choices.Length ? _customDuration.Value : Choices[_duration.SelectedIndex].Duration.Value;

        /// <summary>Shows a duration given on the command line in the list, so the window matches what is running.</summary>
        private void SelectDuration(TimeSpan duration)
        {
            var index = Array.FindIndex(Choices, c => c.Duration == duration);
            if (index < 0)
            {
                _customDuration = duration;
                index = _duration.Items.Add(Session.FormatRemaining(duration));
            }
            _duration.SelectedIndex = index;
        }

        private void UpdateProgramRow()
        {
            var show = SelectedMode == Mode.UntilProgramCloses;
            _programLabel.Visible = _programRow.Visible = show;
            if (show && _program.Items.Count == 0) LoadPrograms();
        }

        private sealed class ProgramItem
        {
            public int Id;
            public string Name;
            public string Title;
            public override string ToString() => Title + "  (" + Name + ")";
        }

        /// <summary>Programs with a visible window, like the taskbar shows them.</summary>
        private void LoadPrograms()
        {
            var self = Process.GetCurrentProcess().Id;
            var items = new List<ProgramItem>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == self || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                    var title = p.MainWindowTitle.Length > 50 ? p.MainWindowTitle.Substring(0, 50) + "…" : p.MainWindowTitle;
                    items.Add(new ProgramItem { Id = p.Id, Name = p.ProcessName + ".exe", Title = title });
                }
                catch (InvalidOperationException) { } // exited while listing
                finally { p.Dispose(); }
            }
            _program.Items.Clear();
            foreach (var i in items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)) _program.Items.Add(i);
            // No preselection: the user must pick the program (and a running session is not switched to a random one).
        }

        private void StartSession()
        {
            var now = DateTime.UtcNow;
            Session session;
            if (SelectedMode == Mode.ForDuration)
                session = Session.ForDuration(now, SelectedDuration, _screen.Checked);
            else if (SelectedMode == Mode.UntilProgramCloses)
            {
                if (!(_program.SelectedItem is ProgramItem item))
                {
                    _status.Show(StatusKind.Warning, "Choose the program to wait for.", "Open it first, then select Refresh.");
                    return;
                }
                _watch = new ProgramWatch(item.Id);
                if (!_watch.IsRunning)
                {
                    _status.Show(StatusKind.Warning, item.Name + " has already closed.", "Select Refresh and choose again.");
                    return;
                }
                session = Session.UntilProgramCloses(now, item.Id, item.Name, _screen.Checked);
            }
            else
                session = Session.UntilStopped(now, _screen.Checked);

            if (!PowerRequest.Start(session.KeepScreenOn))
            {
                _status.Show(StatusKind.Error, "Windows did not accept the request.", "Keep Awake could not stop sleep on this PC.");
                return;
            }
            _session = session;
            _toggle.Text = "Stop";
            _timer.Start();
            Tick();
        }

        /// <summary>
        /// Settings stay editable while running (disabled controls are hard to read in dark mode):
        /// a change restarts the session with the new settings, counting from now.
        /// </summary>
        private void ApplyChangeWhileRunning()
        {
            if (_session == null || _applying) return;
            _applying = true;
            try
            {
                if (SelectedMode == Mode.UntilProgramCloses && !(_program.SelectedItem is ProgramItem)) return; // wait for a choice
                StartSession();
            }
            finally
            {
                _applying = false;
            }
        }

        private bool _applying;

        private void StopSession(string reason)
        {
            PowerRequest.Stop();
            var ran = _session == null ? null : Session.FormatElapsed(DateTime.UtcNow - _session.StartedUtc);
            _session = null;
            _timer.Stop();
            _toggle.Text = "Start";
            ShowIdle(reason + (ran != null ? " Kept awake for " + ran + "." : ""));
        }

        private void ShowIdle(string message)
        {
            _status.Show(StatusKind.Info, message, "Choose how long, then select Start.");
            _tray.Text = "Keep Awake: off";
        }

        private void Tick()
        {
            if (_session == null) return;
            var now = DateTime.UtcNow;
            var running = _session.Mode != Mode.UntilProgramCloses || _watch.IsRunning;
            if (_session.IsOver(now, running))
            {
                var why = _session.Mode == Mode.UntilProgramCloses ? _session.ProgramName + " closed, so Keep Awake stopped." : "Time is up, so Keep Awake stopped.";
                StopSession(why);
                if (!Visible) _tray.ShowBalloonTip(5000, "Keep Awake", why + " The PC can sleep again.", ToolTipIcon.Info);
                return;
            }
            var detail = (_session.EndsAtText() is string until ? until + ".  " : "") +
                         (_session.KeepScreenOn ? "The screen stays on too." : "The screen may still turn off.");
            _status.Show(StatusKind.Success, _session.Describe(now), detail);
            var tip = "Keep Awake: " + _session.Describe(now).Replace("Keeping this PC awake ", "on ");
            _tray.Text = tip.Length > 63 ? tip.Substring(0, 62) + "…" : tip; // NotifyIcon text limit
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && _session != null)
            {
                Hide();
                _tray.Visible = true;
                if (!_trayHintShown)
                {
                    _tray.ShowBalloonTip(4000, "Keep Awake is still on", "It is here in the notification area. Double-click to open it.", ToolTipIcon.Info);
                    _trayHintShown = true;
                }
            }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            _tray.Visible = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            PowerRequest.Stop();
            _timer.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            base.OnFormClosed(e);
        }
    }
}
