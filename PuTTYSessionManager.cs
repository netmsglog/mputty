using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace MuPuTTY
{
    internal class PuTTYSessionInfo
    {
        public string SessionName;
        public string HostName;
        public string Protocol;
        public int Port;
    }

    internal class RemoteFileEntry
    {
        public string Name;
        public string FullPath;
        public bool IsDirectory;
        public long? Size;
        public string Modified;
        public bool IsParentLink;
    }

    internal static class PuTTYSessionManager
    {
        private const string RegistryPath = @"Software\SimonTatham\PuTTY\Sessions";
        private static string _cachedPuttyPath;
        private static readonly Encoding ConsoleEncoding = Encoding.GetEncoding((int)GetOEMCP());
        private static readonly Encoding SystemEncoding = Encoding.Default;

        [DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();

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
            var session = GetSessionDetails(sessionName);
            if (session == null || string.IsNullOrEmpty(session.HostName))
                return "";

            return string.Format("{0}://{1}:{2}", session.Protocol, session.HostName, session.Port);
        }

        public static PuTTYSessionInfo GetSessionDetails(string sessionName)
        {
            string encodedName = Uri.EscapeDataString(sessionName);
            string keyPath = RegistryPath + "\\" + encodedName;
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                if (key == null) return null;

                return new PuTTYSessionInfo
                {
                    SessionName = sessionName,
                    HostName = key.GetValue("HostName", "").ToString(),
                    Protocol = key.GetValue("Protocol", "ssh").ToString(),
                    Port = Convert.ToInt32(key.GetValue("PortNumber", 22))
                };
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

        public static string FindPSFTPPath()
        {
            string puttyPath = FindPuTTYPath();
            string preferredDirectory = null;
            if (!string.IsNullOrEmpty(puttyPath))
                preferredDirectory = Path.GetDirectoryName(puttyPath);

            return FindToolPath("psftp.exe", preferredDirectory);
        }

        public static string FindPSCPPath()
        {
            string puttyPath = FindPuTTYPath();
            string preferredDirectory = null;
            if (!string.IsNullOrEmpty(puttyPath))
                preferredDirectory = Path.GetDirectoryName(puttyPath);

            return FindToolPath("pscp.exe", preferredDirectory);
        }

        public static string GetRemoteWorkingDirectory(string sessionName)
        {
            var output = RunPsftpScript(sessionName, new[] { "pwd" });
            using (var reader = new StringReader(output))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    const string prefix1 = "Remote directory is ";
                    const string prefix2 = "Remote working directory is ";
                    if (line.StartsWith(prefix1, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(prefix1.Length).Trim();
                    if (line.StartsWith(prefix2, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(prefix2.Length).Trim();
                }
            }

            return "/";
        }

        public static List<RemoteFileEntry> ListRemoteDirectory(string sessionName, string remoteDirectory)
        {
            var commands = new List<string>();
            if (!string.IsNullOrEmpty(remoteDirectory))
                commands.Add("cd " + QuotePsftpArgument(remoteDirectory));
            commands.Add("ls");

            string output = RunPsftpScript(sessionName, commands);
            var items = new List<RemoteFileEntry>();

            using (var reader = new StringReader(output))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var item = ParseRemoteFileEntry(remoteDirectory, line);
                    if (item != null)
                        items.Add(item);
                }
            }

            items.Sort((a, b) =>
            {
                int typeCompare = Comparer<int>.Default.Compare(a.IsDirectory ? 0 : 1, b.IsDirectory ? 0 : 1);
                if (typeCompare != 0)
                    return typeCompare;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return items;
        }

        public static string DownloadRemoteFile(string sessionName, string remotePath)
        {
            string localPath = BuildLocalDownloadPath(sessionName, remotePath);
            Directory.CreateDirectory(Path.GetDirectoryName(localPath));

            string tempPath = Path.Combine(
                Path.GetDirectoryName(localPath),
                "mputty-" + Guid.NewGuid().ToString("N") + ".download");
            if (File.Exists(tempPath))
                File.Delete(tempPath);

            string remoteDirectory = GetRemoteDirectory(remotePath);
            string remoteName = GetRemoteName(remotePath);
            var commands = new List<string>();
            if (!string.IsNullOrEmpty(remoteDirectory))
                commands.Add("cd " + QuotePsftpArgument(remoteDirectory));
            commands.Add("get " + QuotePsftpArgument(remoteName) + " " + QuotePsftpArgument(tempPath));

            RunPsftpCommandsViaStdIn(sessionName, commands, 120000);

            if (File.Exists(localPath))
                File.Delete(localPath);
            File.Move(tempPath, localPath);
            return localPath;
        }

        public static string DownloadRemoteEntry(string sessionName, RemoteFileEntry entry)
        {
            if (entry == null)
                throw new ArgumentNullException("entry");

            if (entry.IsDirectory)
                return DownloadRemoteDirectory(sessionName, entry.FullPath);

            return DownloadRemoteFile(sessionName, entry.FullPath);
        }

        /// <summary>
        /// Set the cached PuTTY path (from user selection).
        /// </summary>
        public static void SetPuTTYPath(string path)
        {
            _cachedPuttyPath = path;
        }

        private static string DownloadRemoteDirectory(string sessionName, string remotePath)
        {
            string pscpPath = FindPSCPPath();
            if (pscpPath == null)
                throw new FileNotFoundException("Cannot find pscp.exe. Place it next to putty.exe or ensure it is in PATH.");

            string sessionDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MuPuTTY",
                "Downloads",
                SanitizePathSegment(sessionName));

            Directory.CreateDirectory(sessionDirectory);

            string remoteName = GetRemoteName(remotePath);
            string localTargetPath = Path.Combine(sessionDirectory, SanitizePathSegment(remoteName));
            if (Directory.Exists(localTargetPath))
                Directory.Delete(localTargetPath, true);

            string remoteSource = BuildPscpRemoteSource(sessionName, remotePath);

            var psi = new ProcessStartInfo
            {
                FileName = pscpPath,
                Arguments = BuildArguments("-batch", "-sftp", "-r", remoteSource, sessionDirectory),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                    CreateNoWindow = true
                };

            RunProcessWithCapturedOutput(psi, 120000, "pscp");

            if (!Directory.Exists(localTargetPath))
                throw new IOException("Downloaded directory was not found locally: " + localTargetPath);

            return localTargetPath;
        }

        private static string RunPsftpScript(string sessionName, IEnumerable<string> commands, int timeoutMs = 30000)
        {
            string psftpPath = FindPSFTPPath();
            if (psftpPath == null)
                throw new FileNotFoundException("Cannot find psftp.exe. Place it next to putty.exe or ensure it is in PATH.");

            string batchFile = Path.Combine(Path.GetTempPath(), "MuPuTTY-psftp-" + Guid.NewGuid().ToString("N") + ".txt");
            var lines = new List<string>(commands.Where(c => !string.IsNullOrWhiteSpace(c))) { "bye" };
            File.WriteAllLines(batchFile, lines, SystemEncoding);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = psftpPath,
                    Arguments = string.Format("-batch -load \"{0}\" -b \"{1}\"", sessionName, batchFile),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    CreateNoWindow = true
                };

                return RunProcessWithCapturedOutput(psi, timeoutMs, "psftp");
            }
            finally
            {
                try { File.Delete(batchFile); } catch { }
            }
        }

        private static string RunPsftpCommandsViaStdIn(string sessionName, IEnumerable<string> commands, int timeoutMs)
        {
            string psftpPath = FindPSFTPPath();
            if (psftpPath == null)
                throw new FileNotFoundException("Cannot find psftp.exe. Place it next to putty.exe or ensure it is in PATH.");

            var psi = new ProcessStartInfo
            {
                FileName = psftpPath,
                Arguments = BuildArguments("-batch", "-load", sessionName),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true
            };

            using (var process = Process.Start(psi))
            {
                WriteCommandsToStdIn(process, commands, Encoding.UTF8);
                string output = RunProcessWithCapturedOutput(process, timeoutMs, "psftp");
                return output;
            }
        }

        private static string RunProcessWithCapturedOutput(ProcessStartInfo psi, int timeoutMs, string toolName)
        {
            using (var process = Process.Start(psi))
                return RunProcessWithCapturedOutput(process, timeoutMs, toolName);
        }

        private static string RunProcessWithCapturedOutput(Process process, int timeoutMs, string toolName)
        {
            if (process == null)
                throw new InvalidOperationException(toolName + " failed to start.");

            try
            {
                var stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream);
                var stderrTask = ReadAllBytesAsync(process.StandardError.BaseStream);

                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch { }
                    TryWait(stdoutTask, 2000);
                    TryWait(stderrTask, 2000);
                    string partial = BuildPsftpMessage(
                        DecodeProcessOutput(stdoutTask.IsCompleted ? stdoutTask.Result : null),
                        DecodeProcessOutput(stderrTask.IsCompleted ? stderrTask.Result : null));
                    throw new TimeoutException(DecoratePsftpFailure(partial, true, toolName));
                }

                process.WaitForExit();
                TryWait(stdoutTask, 2000);
                TryWait(stderrTask, 2000);

                string combined = BuildPsftpMessage(
                    DecodeProcessOutput(stdoutTask.Result),
                    DecodeProcessOutput(stderrTask.Result));
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(DecoratePsftpFailure(combined, false, toolName));

                return combined;
            }
            finally
            {
                process.Dispose();
            }
        }

        private static Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            return Task.Factory.StartNew(() =>
            {
                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    return memory.ToArray();
                }
            });
        }

        private static void TryWait(Task task, int timeoutMs)
        {
            try { task.Wait(timeoutMs); } catch { }
        }

        private static string BuildPsftpMessage(string output, string error)
        {
            string combined = ((output ?? "") + Environment.NewLine + (error ?? "")).Trim();
            return combined;
        }

        private static string DecodeProcessOutput(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return string.Empty;

            string utf8 = DecodeWithEncoding(bytes, Encoding.UTF8);
            string system = DecodeWithEncoding(bytes, SystemEncoding);
            string console = DecodeWithEncoding(bytes, ConsoleEncoding);

            if (LooksReadable(utf8))
                return utf8;
            if (LooksReadable(system))
                return system;
            return console;
        }

        private static string DecodeWithEncoding(byte[] bytes, Encoding encoding)
        {
            try
            {
                return encoding.GetString(bytes);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool LooksReadable(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            int badCount = 0;
            foreach (char c in text)
            {
                if (c == '\uFFFD' || c == '?')
                    badCount++;
            }

            return badCount < Math.Max(3, text.Length / 20);
        }

        private static string DecoratePsftpFailure(string message, bool timedOut, string toolName)
        {
            string text = string.IsNullOrEmpty(message)
                ? (timedOut
                    ? toolName + " timed out. The session may be waiting for authentication, host key confirmation, or network connection."
                    : toolName + " command failed.")
                : message;

            string lower = text.ToLowerInvariant();
            if (lower.Contains("host key") ||
                lower.Contains("server's host key") ||
                lower.Contains("authentication") ||
                lower.Contains("access denied") ||
                lower.Contains("password") ||
                lower.Contains("passphrase"))
            {
                return text + Environment.NewLine + Environment.NewLine +
                    "MuPuTTY file browser runs in batch mode. Make sure this PuTTY session can log in non-interactively, for example by using a saved key, Pageant, or an already-trusted host key.";
            }

            return text;
        }

        private static string GetRemoteName(string remotePath)
        {
            if (string.IsNullOrEmpty(remotePath) || remotePath == "/")
                return "root";

            string normalized = remotePath.TrimEnd('/');
            int slashIndex = normalized.LastIndexOf('/');
            if (slashIndex >= 0)
                return normalized.Substring(slashIndex + 1);

            return normalized;
        }

        private static string GetRemoteDirectory(string remotePath)
        {
            if (string.IsNullOrEmpty(remotePath) || remotePath == "/")
                return "/";

            string normalized = remotePath.TrimEnd('/');
            int slashIndex = normalized.LastIndexOf('/');
            if (slashIndex < 0)
                return ".";
            if (slashIndex == 0)
                return "/";

            return normalized.Substring(0, slashIndex);
        }

        private static RemoteFileEntry ParseRemoteFileEntry(string parentDirectory, string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                return null;

            string line = rawLine.Trim();
            if (line.StartsWith("psftp>", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Remote directory is ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Remote working directory is ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Remote directory is now ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Listing directory ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Using username", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Connected to", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("total ", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (line.Contains("<DIR>"))
            {
                var segments = SplitPreservingTail(line, 4);
                if (segments.Length == 4)
                {
                    return CreateRemoteFileEntry(parentDirectory, segments[3], true, null, segments[0] + " " + segments[1]);
                }
            }

            if (line.Length < 10)
                return null;

            char type = line[0];
            if (type != 'd' && type != '-' && type != 'l')
                return null;

            var parts = SplitPreservingTail(line, 9);
            if (parts.Length < 9)
                return null;

            string name = parts[8];
            if (name == "." || name == "..")
                return null;

            long sizeValue;
            long? size = long.TryParse(parts[4], out sizeValue) ? (long?)sizeValue : null;
            string modified = parts[5] + " " + parts[6] + " " + parts[7];
            bool isDirectory = type == 'd';

            if (type == 'l')
            {
                int arrowIndex = name.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrowIndex >= 0)
                    name = name.Substring(0, arrowIndex);
            }

            return CreateRemoteFileEntry(parentDirectory, name, isDirectory, size, modified);
        }

        private static RemoteFileEntry CreateRemoteFileEntry(string parentDirectory, string name, bool isDirectory, long? size, string modified)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            return new RemoteFileEntry
            {
                Name = name,
                FullPath = CombineRemotePath(parentDirectory, name),
                IsDirectory = isDirectory,
                Size = size,
                Modified = modified
            };
        }

        private static string[] SplitPreservingTail(string text, int expectedParts)
        {
            return text.Split(new[] { ' ' }, expectedParts, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string CombineRemotePath(string parentDirectory, string name)
        {
            if (string.IsNullOrEmpty(parentDirectory) || parentDirectory == ".")
                return name;

            if (parentDirectory == "/")
                return "/" + name;

            return parentDirectory.TrimEnd('/') + "/" + name;
        }

        private static string BuildLocalDownloadPath(string sessionName, string remotePath)
        {
            string baseDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MuPuTTY",
                "Downloads",
                SanitizePathSegment(sessionName));

            string relativePath = remotePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (relativePath.Length == 0)
                relativePath = "downloaded-file";

            string[] parts = relativePath.Split(Path.DirectorySeparatorChar);
            for (int i = 0; i < parts.Length; i++)
                parts[i] = SanitizePathSegment(parts[i]);

            return Path.Combine(new[] { baseDirectory }.Concat(parts).ToArray());
        }

        private static string SanitizePathSegment(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "_";

            foreach (char invalid in Path.GetInvalidFileNameChars())
                value = value.Replace(invalid, '_');

            return value.Replace(':', '_');
        }

        private static string FindToolPath(string executableName, string preferredDirectory)
        {
            if (!string.IsNullOrEmpty(preferredDirectory))
            {
                string preferred = Path.Combine(preferredDirectory, executableName);
                if (File.Exists(preferred))
                    return preferred;
            }

            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, executableName);
            if (File.Exists(local))
                return local;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(entry))
                    continue;

                string candidate = Path.Combine(entry.Trim(), executableName);
                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        private static string QuotePsftpArgument(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static string BuildPscpRemoteSource(string sessionName, string remotePath)
        {
            string escapedPath = (remotePath ?? string.Empty).Replace("\"", "\\\"");
            return sessionName + ":" + "\"" + escapedPath + "\"";
        }

        private static string BuildArguments(params string[] arguments)
        {
            var builder = new StringBuilder();
            foreach (string argument in arguments)
            {
                if (builder.Length > 0)
                    builder.Append(' ');
                builder.Append(QuoteCommandLineArgument(argument));
            }
            return builder.ToString();
        }

        private static string QuoteCommandLineArgument(string argument)
        {
            if (string.IsNullOrEmpty(argument))
                return "\"\"";

            bool needsQuotes = argument.IndexOfAny(new[] { ' ', '\t', '"' }) >= 0;
            if (!needsQuotes)
                return argument;

            var builder = new StringBuilder();
            builder.Append('"');

            int backslashCount = 0;
            foreach (char c in argument)
            {
                if (c == '\\')
                {
                    backslashCount++;
                    continue;
                }

                if (c == '"')
                {
                    builder.Append('\\', backslashCount * 2 + 1);
                    builder.Append('"');
                    backslashCount = 0;
                    continue;
                }

                if (backslashCount > 0)
                {
                    builder.Append('\\', backslashCount);
                    backslashCount = 0;
                }

                builder.Append(c);
            }

            if (backslashCount > 0)
                builder.Append('\\', backslashCount * 2);

            builder.Append('"');
            return builder.ToString();
        }

        private static void WriteCommandsToStdIn(Process process, IEnumerable<string> commands, Encoding encoding)
        {
            var lines = new List<string>(commands.Where(c => !string.IsNullOrWhiteSpace(c))) { "bye" };
            byte[] bytes = encoding.GetBytes(string.Join(Environment.NewLine, lines) + Environment.NewLine);
            process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            process.StandardInput.BaseStream.Flush();
            process.StandardInput.Close();
        }
    }
}
