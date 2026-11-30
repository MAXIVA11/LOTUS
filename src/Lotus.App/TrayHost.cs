using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Lotus.Core;
using Forms = System.Windows.Forms;

namespace Lotus.App
{
    /// <summary>
    /// The notifier that sits next to the clock. It runs as the signed-in user with
    /// no special rights, reads the activity log, and shows a pop-up whenever LOTUS
    /// Guard blocks a device.
    /// </summary>
    public sealed class TrayHost : IDisposable
    {
        private readonly Forms.NotifyIcon icon;
        private readonly ActivityTail tail = new ActivityTail(LotusPaths.EventsFile);
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly Action openMain;
        private TrayMenuWindow menu;
        /// <summary>
        /// What happened while the screen was locked. A pop-up nobody is there to
        /// see says nothing, so these are shown when the screen is unlocked.
        /// </summary>
        private readonly System.Collections.Generic.List<LotusEvent> whileLocked =
            new System.Collections.Generic.List<LotusEvent>();
        private bool locked;
        private int ticks;
        private string state = "";

        public TrayHost(Action openMain)
        {
            this.openMain = openMain;
            icon = new Forms.NotifyIcon { Icon = LoadIcon(), Text = "LOTUS", Visible = true };
            icon.MouseClick += OnIconClick;
            timer.Tick += (s, e) => Poll();
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            UpdateState();
            timer.Start();
        }

        private static System.Drawing.Icon LoadIcon()
        {
            Uri uri = new Uri("pack://application:,,,/Assets/lotus.ico");
            using (Stream stream = Application.GetResourceStream(uri).Stream)
            {
                return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            }
        }

        private void OnIconClick(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                openMain();
                return;
            }
            menu?.Close();
            menu = new TrayMenuWindow(state, openMain, () => Application.Current.Shutdown());
            menu.Closed += (s, a) => menu = null;
            menu.Show();
        }

        private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            // Windows raises this on a thread of its own.
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                switch (e.Reason)
                {
                    case Microsoft.Win32.SessionSwitchReason.SessionLock:
                    case Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect:
                        locked = true;
                        break;
                    case Microsoft.Win32.SessionSwitchReason.SessionUnlock:
                    case Microsoft.Win32.SessionSwitchReason.ConsoleConnect:
                        locked = false;
                        foreach (LotusEvent waiting in whileLocked) ToastWindow.Show(waiting, openMain);
                        whileLocked.Clear();
                        break;
                }
            }));
        }

        private void Notify(LotusEvent e)
        {
            if (!locked)
            {
                ToastWindow.Show(e, openMain);
                return;
            }
            // The last few are enough to say that something happened. The Devices page has the rest.
            if (whileLocked.Count >= 4) whileLocked.RemoveAt(0);
            whileLocked.Add(e);
        }

        /// <summary>The device the last "lookalike" pop-up was about, until the next line about a blocked device.</summary>
        private string lookalikeId = "";

        private void Poll()
        {
            foreach (LotusEvent e in tail.ReadNew())
            {
                if (e.Type == EventTypes.Lookalike)
                {
                    lookalikeId = e.DeviceId ?? "";
                    Notify(e);
                }
                else if (e.Type == EventTypes.Tamper)
                {
                    Notify(e);
                }
                else if (e.Type == EventTypes.Blocked)
                {
                    // A copy of a trusted device was announced a moment ago with the stronger words.
                    // The line that says it was blocked as well would only repeat that.
                    bool said = lookalikeId.Length > 0 &&
                                string.Equals(lookalikeId, e.DeviceId, StringComparison.OrdinalIgnoreCase);
                    lookalikeId = "";
                    if (!said) Notify(e);
                }
            }
            // The policy rarely changes, so look at it every five seconds only.
            if (++ticks % 5 == 0) UpdateState();
        }

        private void UpdateState()
        {
            // The notifier has no rights of its own and cannot read the policy. It
            // reads the small status file LOTUS Guard keeps for it.
            PublicStatus status = PublicStatus.Read();
            if (!status.Known)
            {
                state = "";
                icon.Text = "LOTUS";
                return;
            }
            state = status.Lockdown ? "LOCKED DOWN" : status.Armed ? "ARMED" : "DISARMED";
            icon.Text = "LOTUS: " + state.ToLowerInvariant();
        }

        public void Dispose()
        {
            timer.Stop();
            // The event belongs to the whole program and would keep this object alive.
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
