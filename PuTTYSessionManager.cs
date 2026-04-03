using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace MuPuTTY
{
    internal static class PuTTYSessionManager
    {
        private const string RegistryPath = @"Software\SimonTatham\PuTTY\Sessions";
        private static string _cachedPuttyPath;

        /// <summary>
        /// Read saved PuTTY sessions from the Windows Registry.
        /// Returns decoded session names sorted alphabetically.
        /// </summary>
        public static List<string> LoadSessions()
        {
            var sessions = new List<string>();
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                if (key == null) return sessions;
                foreach (var name in key.GetSubKeyNames())
                {
                    // PuTTY URL-encodes session names in the registry
                    string decoded = Uri.UnescapeDataString(name);
                    if (!string.Equals(decoded, "Default Settings", StringComparison.OrdinalIgnoreCase))
                        sessions.Add(decoded);
                }
            }
            sessions.Sort(StringComparer.OrdinalIgnoreCase);
            return sessions;
        }

        /// <summary>
        /// Get session details (HostName, Protocol, Port) for display purposes.
        /// </summary>
        public static string GetSessionInfo(string sessionName)
        {
            string encodedName = Uri.EscapeDataString(sessionName);
            string keyPath = RegistryPath + "\\" + encodedName;
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                if (key == null) return "";
                string host = key.GetValue("HostName", "").ToString();
                string protocol = key.GetValue("Protocol", "ssh").ToString();
                int port = Convert.ToInt32(key.GetValue("PortNumber", 22));
                if (string.IsNullOrEmpty(host)) return "";
                return string.Format("{0}://{1}:{2}", protocol, host, port);
            }
        }

        /// <summary>
        /// Launch PuTTY with the given session name and return the process + window handle.
        /// </summary>
        public static Process LaunchSession(string sessionName)
        {
            string puttyPath = FindPuTTYPath();
            if (puttyPath == null)
                throw new FileNotFoundException("Cannot find putty.exe. Place it next to MuPuTTY.exe or ensure it is in PATH.");

            var psi = new ProcessStartInfo
            {
                FileName = puttyPath,
                Arguments = string.Format("-load \"{0}\"", sessionName),
                UseShellExecute = false
            };

            var process = Process.Start(psi);
            process.EnableRaisingEvents = true;
            return process;
        }

        /// <summary>
        /// Wait for the process to create its main window and return the handle.
        /// Polls up to ~3 seconds.
        /// </summary>
        public static IntPtr WaitForMainWindow(Process process, int timeoutMs = 3000)
        {
            try { process.WaitForInputIdle(timeoutMs); } catch { }

            int elapsed = 0;
            while (elapsed < timeoutMs)
            {
                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero)
                    return process.MainWindowHandle;
                Thread.Sleep(100);
                elapsed += 100;
            }
            return process.MainWindowHandle;
        }

        /// <summary>
        /// Find putty.exe: same directory as this exe, then PATH.
        /// </summary>
        public static string FindPuTTYPath()
        {
            if (_cachedPuttyPath != null && File.Exists(_cachedPuttyPath))
                return _cachedPuttyPath;

            // Check next to our executable
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string local = Path.Combine(dir, "putty.exe");
            if (File.Exists(local))
            {
                _cachedPuttyPath = local;
                return local;
            }

            // Search PATH
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string p in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                string candidate = Path.Combine(p.Trim(), "putty.exe");
                if (File.Exists(candidate))
                {
                    _cachedPuttyPath = candidate;
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Set the cached PuTTY path (from user selection).
        /// </summary>
        public static void SetPuTTYPath(string path)
        {
            _cachedPuttyPath = path;
        }
    }
}
