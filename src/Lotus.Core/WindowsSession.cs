using System;
using System.Runtime.InteropServices;

namespace Lotus.Core
{
    /// <summary>
    /// Whether someone is at this computer: signed in at its own screen, with
    /// the screen unlocked. A session over Remote Desktop does not count, and
    /// while one is open the computer's own screen shows the lock screen anyway.
    /// </summary>
    public static class WindowsSession
    {
        private const uint NoSession = 0xFFFFFFFF;
        private const int WTSSessionInfoEx = 25;
        private const int StateActive = 0;
        private const int FlagsLocked = 0;
        private const int FlagsUnlocked = 1;

        [DllImport("kernel32.dll")]
        private static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSQuerySessionInformationW(IntPtr server, uint session, int infoClass,
            out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);

        public static SessionState Read()
        {
            try
            {
                uint console = WTSGetActiveConsoleSessionId();
                // No session is attached to the screen: nobody is signed in there.
                if (console == NoSession) return SessionState.Away;

                if (!WTSQuerySessionInformationW(IntPtr.Zero, console, WTSSessionInfoEx, out IntPtr buffer, out int bytes))
                {
                    return SessionState.Unknown;
                }
                try
                {
                    // WTSINFOEX: the level, then for level 1 the session number, its state and
                    // the lock flags. The numbers sit at 8, 12 and 16 on every Windows LOTUS runs on.
                    if (buffer == IntPtr.Zero || bytes < 20 || Marshal.ReadInt32(buffer, 0) != 1) return SessionState.Unknown;
                    int state = Marshal.ReadInt32(buffer, 12);
                    int flags = Marshal.ReadInt32(buffer, 16);
                    // The sign-in screen is a session too, one that nobody is using yet.
                    if (state != StateActive) return SessionState.Away;
                    if (flags == FlagsUnlocked) return SessionState.Present;
                    return flags == FlagsLocked ? SessionState.Away : SessionState.Unknown;
                }
                finally
                {
                    WTSFreeMemory(buffer);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return SessionState.Unknown;
            }
        }
    }
}
