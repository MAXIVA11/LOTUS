using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Lotus.Core;

namespace Lotus.Linux
{
    /// <summary>
    /// Whether someone is at this computer: signed in at its own screen or
    /// console, with the screen unlocked. systemd's login manager keeps that
    /// record, and "loginctl" reads it. A session over SSH does not count: the
    /// person is somewhere else. A computer nobody is signed in to at all counts
    /// as left alone, which is what a server in a rack is.
    /// </summary>
    internal static class LinuxSession
    {
        private static readonly string[] Places = { "/usr/bin/loginctl", "/bin/loginctl" };

        public static SessionState Read()
        {
            string loginctl = Array.Find(Places, File.Exists);
            if (loginctl == null) return SessionState.Unknown;

            string list = Run(loginctl, "list-sessions", "--no-legend");
            if (list == null) return SessionState.Unknown;
            var ids = new List<string>();
            foreach (string line in list.Split('\n'))
            {
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && IsSessionId(parts[0]) && ids.Count < 200) ids.Add(parts[0]);
            }
            if (ids.Count == 0) return SessionState.Away;

            var arguments = new List<string> { "show-session" };
            arguments.AddRange(ids);
            foreach (string property in new[] { "Active", "Remote", "Class", "Seat", "State", "LockedHint" })
            {
                arguments.Add("-p");
                arguments.Add(property);
            }
            string shown = Run(loginctl, arguments.ToArray());
            return shown == null ? SessionState.Unknown : Judge(shown);
        }

        /// <summary>
        /// Reads what "loginctl show-session" printed for one or more sessions: a
        /// block of Name=Value lines for each, with an empty line between them.
        /// </summary>
        internal static SessionState Judge(string shown)
        {
            bool anyBlock = false;
            foreach (string block in (shown ?? "").Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string line in block.Split('\n'))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0) values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                }
                if (values.Count == 0) continue;
                anyBlock = true;
                bool atTheScreen = Get(values, "Class") == "user" && Get(values, "Remote") == "no" &&
                                   Get(values, "Seat").Length > 0 && Get(values, "Active") == "yes" &&
                                   Get(values, "State") == "active";
                // A login manager too old to know about locking leaves the line out. That counts as not locked.
                if (atTheScreen && Get(values, "LockedHint") != "yes") return SessionState.Present;
            }
            return anyBlock ? SessionState.Away : SessionState.Unknown;
        }

        private static string Get(Dictionary<string, string> values, string key)
        {
            return values.TryGetValue(key, out string value) ? value : "";
        }

        /// <summary>Session IDs are short and made of letters and digits. Anything else is not passed on as an argument.</summary>
        private static bool IsSessionId(string text)
        {
            if (text.Length == 0 || text.Length > 32) return false;
            foreach (char c in text)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_')) return false;
            }
            return true;
        }

        private static string Run(string program, params string[] arguments)
        {
            try
            {
                var start = new ProcessStartInfo(program)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                foreach (string argument in arguments) start.ArgumentList.Add(argument);
                using (Process process = Process.Start(start))
                {
                    if (process == null) return null;
                    // Read the errors off as well, or a full pipe would stall the program.
                    process.ErrorDataReceived += (s, e) => { };
                    process.BeginErrorReadLine();
                    // Read in the background, so that a program that hangs cannot hold up the daemon.
                    System.Threading.Tasks.Task<string> output = process.StandardOutput.ReadToEndAsync();
                    if (!process.WaitForExit(3000))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (InvalidOperationException)
                        {
                        }
                        return null;
                    }
                    return process.ExitCode == 0 && output.Wait(1000) ? output.Result : null;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException ||
                                       ex is InvalidOperationException)
            {
                return null;
            }
        }
    }
}
