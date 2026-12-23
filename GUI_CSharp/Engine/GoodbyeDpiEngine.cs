using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace GUI.Engine
{
    public sealed class GoodbyeDpiPreset
    {
        public string Id { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string ShortLabel { get; init; } = "";
        public string Arguments { get; init; } = "";
        public string Description { get; init; } = "";

        public override string ToString() => DisplayName;
    }

    public static class GoodbyeDpiEngine
    {
        private const string ProcessName = "goodbyedpi";
        public const string DefaultModeId = "git_safe_reverse";

        public static readonly IReadOnlyList<GoodbyeDpiPreset> Presets = new List<GoodbyeDpiPreset>
        {
            new GoodbyeDpiPreset
            {
                Id = "git_safe_reverse",
                DisplayName = "Git-Safe Reverse Frag (Recommended — No Fake TTL)",
                ShortLabel = "Git-Safe Reverse",
                Arguments = "-f 2 -e 2 --reverse-frag --max-payload",
                Description = "• Splits HTTP/HTTPS packets (2-byte reverse fragmentation) without sending Fake Request packets.\n• Bypasses ISP SNI blocks while keeping git push (HTTPS), SSH, and dev tools working."
            },
            new GoodbyeDpiPreset
            {
                Id = "git_safe_native",
                DisplayName = "Git-Safe Native Frag (Most Stable for Dev / Git)",
                ShortLabel = "Git-Safe Native",
                Arguments = "-f 2 -e 2 --native-frag --max-payload",
                Description = "• Uses standard in-order TCP fragmentation (--native-frag) with no Fake Request packets.\n• Maximum compatibility with strict TLS servers, GitHub git push, and API endpoints."
            },
            new GoodbyeDpiPreset
            {
                Id = "mode_5",
                DisplayName = "Mode -5 (2_any_country — Auto TTL Fake Packet)",
                ShortLabel = "Mode -5",
                Arguments = "-5",
                Description = "• Standard GoodbyeDPI default (-f 2 -e 2 --auto-ttl --reverse-frag --max-payload).\n• Strong DPI bypass, but --auto-ttl fake packets may reset git push (HTTPS) connections."
            },
            new GoodbyeDpiPreset
            {
                Id = "mode_6",
                DisplayName = "Mode -6 (Modern — Wrong SEQ Fake Packet)",
                ShortLabel = "Mode -6",
                Arguments = "-6",
                Description = "• Sends Fake Requests with past TCP SEQ/ACK (--wrong-seq) instead of --auto-ttl.\n• Useful when Mode -5 fails on certain routes or ISP equipment."
            },
            new GoodbyeDpiPreset
            {
                Id = "mode_1",
                DisplayName = "Mode -1 (Legacy — Most Compatible)",
                ShortLabel = "Mode -1",
                Arguments = "-1",
                Description = "• Classic mode (-p -r -s -f 2 -k 2 -n -e 2) without Fake Request packets.\n• Compatible with older routers and safe for git push."
            },
            new GoodbyeDpiPreset
            {
                Id = "mode_2",
                DisplayName = "Mode -2 (Legacy — Faster HTTPS)",
                ShortLabel = "Mode -2",
                Arguments = "-2",
                Description = "• Classic mode with 40-byte HTTPS fragmentation (-p -r -s -f 2 -k 2 -n -e 40).\n• Faster HTTPS handshake and safe for Git / Terminal."
            },
            new GoodbyeDpiPreset
            {
                Id = "git_safe_dns",
                DisplayName = "Git-Safe Reverse + DNS Redirect (Yandex DNS)",
                ShortLabel = "Git-Safe + DNS",
                Arguments = "-f 2 -e 2 --reverse-frag --max-payload --dns-addr 77.88.8.8 --dns-port 1253 --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253",
                Description = "• Combines Git-Safe Reverse Frag with non-standard port DNS redirection (77.88.8.8:1253).\n• Bypasses both ISP DNS poisoning and SNI inspection without breaking git push."
            },
            new GoodbyeDpiPreset
            {
                Id = "mode_5_dns",
                DisplayName = "Mode -5 + DNS Redirect (2_any_country_dnsredir)",
                ShortLabel = "Mode -5 + DNS",
                Arguments = "-5 --dns-addr 77.88.8.8 --dns-port 1253 --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253",
                Description = "• Full Mode -5 with Yandex DNS redirection on port 1253.\n• Bypasses strict DNS + DPI blocks (note: --auto-ttl may affect git push over HTTPS)."
            }
        };

        // Exit codes of the elevated helper ("--goodbyedpi-op"), the only thing it can report back to the GUI
        private const int ExitFailed = 1;
        private const int ExitFilesMissing = 10;
        private const int ExitStoppedEarly = 11;
        private const int ExitDriverBlocked = 12;

        private static int _lastStartError = ExitFailed;
        public static int HelperExitCode(bool success) => success ? 0 : _lastStartError;

        private static string ErrorText(int code) => code switch
        {
            ExitFilesMissing => "GoodbyeDPI files are missing or blocked. Check your antivirus quarantine.",
            ExitStoppedEarly => "GoodbyeDPI closed right after starting. Try another mode.",
            ExitDriverBlocked => "The WinDivert driver did not start. Antivirus, an anti-cheat or Windows may be blocking it.",
            _ => $"Operation failed (exit code {code})."
        };

        // Name the bundled WinDivert.dll registers its driver under
        private const string DriverService = "WinDivert1.4";
        private const int DriverStartTimeoutMs = 5000;

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS
        {
            public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool QueryServiceStatus(IntPtr service, out SERVICE_STATUS status);
        [DllImport("advapi32.dll")]
        private static extern bool CloseServiceHandle(IntPtr handle);

        private const uint SC_MANAGER_CONNECT = 0x1;
        private const uint SERVICE_QUERY_STATUS = 0x4;
        private const uint SERVICE_RUNNING = 4;
        private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;

        // null = Windows would not say
        private static bool? IsDriverRunning()
        {
            IntPtr manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (manager == IntPtr.Zero) return null;
            IntPtr service = IntPtr.Zero;
            try
            {
                service = OpenServiceW(manager, DriverService, SERVICE_QUERY_STATUS);
                if (service == IntPtr.Zero)
                {
                    return Marshal.GetLastWin32Error() == ERROR_SERVICE_DOES_NOT_EXIST ? false : null;
                }
                return QueryServiceStatus(service, out var status) ? status.CurrentState == SERVICE_RUNNING : null;
            }
            finally
            {
                if (service != IntPtr.Zero) CloseServiceHandle(service);
                CloseServiceHandle(manager);
            }
        }

        // A running process proves nothing: when the driver is blocked, goodbyedpi sleeps 20 s before it exits.
        // 0 once the driver runs, else the error code.
        private static int WaitUntilWorking(Func<bool> processAlive)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                Thread.Sleep(250);
                // Gone after seconds without a driver: the watchdog gave up on the same check a moment earlier
                if (!processAlive()) return sw.ElapsedMilliseconds > 3000 ? ExitDriverBlocked : ExitStoppedEarly;
                if (IsDriverRunning() != false) return 0;
                if (sw.ElapsedMilliseconds > DriverStartTimeoutMs) return ExitDriverBlocked;
            }
        }

        private static EventWaitHandle? _stopEvent;
        private static EventWaitHandle? _reloadEvent;

        // True while the goodbyedpi that runs was started (or restarted / taken over with a watchdog) by this GUI
        // session. "Stops automatically on GUI exit" applies only to that one: an instance the user started outside
        // the GUI is left alone on exit instead of being killed (or waited on for a watchdog that does not exist).
        private static volatile bool _startedBySession;

        public static bool IsStartedByThisSession => _startedBySession && IsRunning();

        private static string GetStopEventName(int parentPid) => $"Local\\GUI_GoodbyeDPI_Stop_{parentPid}";
        private static string GetReloadEventName(int parentPid) => $"Local\\GUI_GoodbyeDPI_Reload_{parentPid}";

        private static string GetActiveModeFilePath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GUI", "goodbyedpi");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "active_mode.txt");
        }

        public static GoodbyeDpiPreset GetPreset(string? modeId)
        {
            if (!string.IsNullOrWhiteSpace(modeId))
            {
                foreach (var p in Presets)
                {
                    if (string.Equals(p.Id, modeId.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return p;
                    }
                }
            }
            return Presets[0];
        }

        public static void SaveActiveModeId(string modeId)
        {
            try
            {
                File.WriteAllText(GetActiveModeFilePath(), GetPreset(modeId).Id);
            }
            catch { }
        }

        public static GoodbyeDpiPreset GetActivePreset()
        {
            try
            {
                string path = GetActiveModeFilePath();
                if (File.Exists(path))
                {
                    string id = File.ReadAllText(path).Trim();
                    return GetPreset(id);
                }
            }
            catch { }
            return Presets[0];
        }

        public static bool IsRunning()
        {
            try
            {
                var procs = Process.GetProcessesByName(ProcessName);
                bool running = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                return running;
            }
            catch
            {
                return false;
            }
        }

        public static string? ResolveExecutablePath()
        {
            // 1. Extract embedded x86_64 resources (verified against the embedded copy on every launch)
            try
            {
                string extractDir = GetExtractDirectory();

                string exePath = Path.Combine(extractDir, "goodbyedpi.exe");
                ExtractResourceIfChanged("GUI.Goodbyedpi.goodbyedpi.exe", exePath);
                ExtractResourceIfChanged("GUI.Goodbyedpi.WinDivert.dll", Path.Combine(extractDir, "WinDivert.dll"));
                ExtractResourceIfChanged("GUI.Goodbyedpi.WinDivert64.sys", Path.Combine(extractDir, "WinDivert64.sys"));

                if (File.Exists(exePath))
                {
                    return exePath;
                }
            }
            catch (Exception ex)
            {
                Program.Log($"GoodbyeDpiEngine extract fallback failed: {ex.Message}");
            }

            // 2. Fallback: check local directory
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string localCandidate = Path.Combine(baseDir, "goodbyedpi.exe");
            if (File.Exists(localCandidate))
            {
                return Path.GetFullPath(localCandidate);
            }

            return null;
        }

        private static string GetExtractDirectory()
        {
            // goodbyedpi.exe is always launched elevated. When elevated, extract under Program Files
            // (admin-only write) so a non-elevated process cannot swap the binaries before launch.
            if (Utils.ProcessHelper.IsAdministrator())
            {
                try
                {
                    string protectedDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "GUI", "goodbyedpi", "x86_64");
                    Directory.CreateDirectory(protectedDir);
                    return protectedDir;
                }
                catch (Exception ex)
                {
                    Program.Log($"GoodbyeDpiEngine: cannot use Program Files extract dir: {ex.Message}");
                }
            }

            string userDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GUI", "goodbyedpi", "x86_64");
            Directory.CreateDirectory(userDir);
            return userDir;
        }

        private static void ExtractResourceIfChanged(string resourceName, string targetPath)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream == null) return;

            byte[] expected;
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                expected = ms.ToArray();
            }

            // Re-extract when missing, truncated by an interrupted write, outdated, or tampered with
            try
            {
                if (File.Exists(targetPath) && File.ReadAllBytes(targetPath).AsSpan().SequenceEqual(expected))
                {
                    return;
                }
            }
            catch { }

            string tmpPath = targetPath + ".tmp";
            try
            {
                File.WriteAllBytes(tmpPath, expected);
                File.Move(tmpPath, targetPath, overwrite: true);
            }
            catch (Exception ex)
            {
                // e.g. WinDivert64.sys still loaded by the driver; keep the existing file
                Program.Log($"GoodbyeDpiEngine: could not update '{Path.GetFileName(targetPath)}': {ex.Message}");
                try { File.Delete(tmpPath); } catch { }
            }
        }

        public static (bool Success, string Message) SetEnabled(bool enable, string? modeId = null)
        {
            int currentPid = Environment.ProcessId;
            var preset = GetPreset(modeId);

            if (enable)
            {
                SaveActiveModeId(preset.Id);
                EnsureEventsInitialized(currentPid);
                if (IsRunning())
                {
                    return _startedBySession
                        ? (true, $"GoodbyeDPI is already running ({preset.ShortLabel}).")
                        : (true, "GoodbyeDPI is already running outside GUI; it will keep running after GUI exits.");
                }
            }
            else
            {
                if (!IsRunning())
                {
                    _startedBySession = false;
                    return (true, "GoodbyeDPI is already stopped.");
                }

                // First try signaling the elevated watchdog owned by this GUI session (no UAC needed).
                // Without one (started outside GUI) that would only wait 2.5s for nothing.
                if (_startedBySession && TrySignalWatchdogStop())
                {
                    _startedBySession = false;
                    return (true, "GoodbyeDPI stopped successfully.");
                }
            }

            (bool Success, string Message) result;
            if (Utils.ProcessHelper.IsAdministrator())
            {
                result = SetEnabledDirect(enable, currentPid, preset.Id);
            }
            else
            {
                var (ok, msg) = RunElevatedHelper(enable ? "start" : "stop", currentPid, preset.Id);
                result = !ok
                    ? (false, msg)
                    : (true, enable ? $"GoodbyeDPI started ({preset.ShortLabel})." : "GoodbyeDPI stopped successfully.");
            }

            if (result.Success) _startedBySession = enable;
            return result;
        }

        public static (bool Success, string Message) SwitchModeIfRunning(string modeId)
        {
            var preset = GetPreset(modeId);
            SaveActiveModeId(preset.Id);

            if (!IsRunning())
            {
                return (true, $"Ready ({preset.ShortLabel})");
            }

            int currentPid = Environment.ProcessId;
            EnsureEventsInitialized(currentPid);

            // 1. Signal the elevated watchdog to reload goodbyedpi.exe with the new mode (no UAC prompt)
            int? reload = _startedBySession ? TrySignalWatchdogReload() : null;
            if (reload == 0) return (true, $"Switched active mode to {preset.ShortLabel}.");
            if (reload != null) return (false, ErrorText(reload.Value));

            // 2. No watchdog handled it (e.g. goodbyedpi started outside this session): restart it ourselves.
            // The restarted process gets this session's watchdog, so from here on it stops on GUI exit.
            var result = Utils.ProcessHelper.IsAdministrator()
                ? RestartDirect(currentPid, preset.Id)
                : RunElevatedHelper("restart", currentPid, preset.Id);
            if (!result.Success) return result;

            _startedBySession = true;
            return (true, $"Switched active mode to {preset.ShortLabel}.");
        }

        // Replaces the running goodbyedpi with one in the given mode and attaches a watchdog to this GUI session
        public static (bool Success, string Message) RestartDirect(int parentPid, string? modeId)
        {
            var preset = string.IsNullOrWhiteSpace(modeId) ? GetActivePreset() : GetPreset(modeId);
            SaveActiveModeId(preset.Id);
            KillGoodbyeDpiProcessOnly();

            if (!StartGoodbyeDpiProcess(preset, out string err))
            {
                return (false, err);
            }
            if (parentPid > 0) SpawnWatchdog(parentPid);
            return (true, $"GoodbyeDPI restarted ({preset.ShortLabel}).");
        }

        // Runs this exe elevated as "--goodbyedpi-op <op> <parentPid> <modeId>" (no console window flashes)
        private static (bool Success, string Message) RunElevatedHelper(string op, int parentPid, string modeId)
        {
            try
            {
                string? selfExe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(selfExe))
                {
                    return (false, "Could not determine application path for elevation.");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = selfExe,
                    Arguments = $"--goodbyedpi-op {op} {parentPid} {modeId}",
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return (false, "UAC prompt was cancelled.");
                }

                if (!proc.WaitForExit(30000))
                {
                    return (false, "Operation timed out waiting for elevated helper.");
                }

                return proc.ExitCode == 0
                    ? (true, "")
                    : (false, ErrorText(proc.ExitCode));
            }
            catch (System.ComponentModel.Win32Exception wEx) when (wEx.NativeErrorCode == 1223)
            {
                return (false, "UAC prompt was cancelled.");
            }
            catch (Exception ex)
            {
                return (false, $"Administrator permission required: {ex.Message}");
            }
        }

        private static void EnsureEventsInitialized(int pid)
        {
            try
            {
                if (_stopEvent == null)
                {
                    _stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, GetStopEventName(pid));
                }
                _stopEvent.Reset();

                if (_reloadEvent == null)
                {
                    _reloadEvent = new EventWaitHandle(false, EventResetMode.AutoReset, GetReloadEventName(pid));
                }
                _reloadEvent.Reset();
            }
            catch (Exception ex)
            {
                Program.Log($"EnsureEventsInitialized failed: {ex.Message}");
            }
        }

        private static HashSet<int> GetRunningProcessIds()
        {
            var pids = new HashSet<int>();
            try
            {
                var procs = Process.GetProcessesByName(ProcessName);
                foreach (var p in procs)
                {
                    try { pids.Add(p.Id); } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return pids;
        }

        // null = no watchdog took the signal, 0 = switched, else the error code of the new process
        private static int? TrySignalWatchdogReload()
        {
            try
            {
                if (_reloadEvent == null)
                {
                    try
                    {
                        _reloadEvent = EventWaitHandle.OpenExisting(GetReloadEventName(Environment.ProcessId));
                    }
                    catch
                    {
                        try
                        {
                            _reloadEvent = new EventWaitHandle(false, EventResetMode.AutoReset, GetReloadEventName(Environment.ProcessId));
                        }
                        catch { }
                    }
                }

                if (_reloadEvent != null)
                {
                    var oldPids = GetRunningProcessIds();
                    _reloadEvent.Set();

                    // Success only once a watchdog really replaced the process: with no watchdog listening, the old
                    // goodbyedpi keeps running in the old mode and "still running" must not read as "switched".
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 4000)
                    {
                        Thread.Sleep(50);
                        var currentPids = GetRunningProcessIds();
                        if (currentPids.Count > 0 && !currentPids.Overlaps(oldPids))
                        {
                            return WaitUntilWorking(IsRunning);
                        }
                    }

                    // Nobody consumed it: clear it so a watchdog started later does not reload out of the blue
                    _reloadEvent.Reset();
                    Program.Log("GoodbyeDpiEngine: reload signal not handled (no watchdog for this session).");
                }
            }
            catch { }
            return null;
        }

        private static bool TrySignalWatchdogStop()
        {
            try
            {
                if (_stopEvent == null)
                {
                    try
                    {
                        _stopEvent = EventWaitHandle.OpenExisting(GetStopEventName(Environment.ProcessId));
                    }
                    catch
                    {
                        try
                        {
                            _stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, GetStopEventName(Environment.ProcessId));
                        }
                        catch { }
                    }
                }

                if (_stopEvent != null)
                {
                    _stopEvent.Set();
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 2500)
                    {
                        if (!IsRunning()) return true;
                        Thread.Sleep(50);
                    }
                }
            }
            catch { }
            return !IsRunning();
        }

        public static void StopOnExit()
        {
            try
            {
                if (!IsRunning())
                {
                    return;
                }

                if (!_startedBySession)
                {
                    Program.Log("GoodbyeDPI was started outside GUI -> left running on exit.");
                    return;
                }

                // 1. Signal watchdog event (stops elevated goodbyedpi without UAC prompt)
                if (TrySignalWatchdogStop())
                {
                    Program.Log("GoodbyeDPI stopped via watchdog signal on exit.");
                    return;
                }

                // 2. Try killing directly (works when running as admin or same privilege)
                try
                {
                    KillAllProcessesDirect();
                }
                catch { }
            }
            catch (Exception ex)
            {
                Program.Log($"StopOnExit error: {ex.Message}");
            }
            finally
            {
                _stopEvent?.Dispose();
                _stopEvent = null;
                _reloadEvent?.Dispose();
                _reloadEvent = null;
            }
        }

        private static bool StartGoodbyeDpiProcess(GoodbyeDpiPreset preset, out string errorMessage)
        {
            int error = StartAndVerify(preset);
            errorMessage = error == 0 ? "" : ErrorText(error);
            if (error != 0)
            {
                _lastStartError = error;
                Program.Log($"GoodbyeDpiEngine: start of '{preset.Id}' failed: {errorMessage}");
            }
            return error == 0;
        }

        private static int StartAndVerify(GoodbyeDpiPreset preset)
        {
            string? exePath = ResolveExecutablePath();
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return ExitFilesMissing;

            string dir = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory;
            if (!File.Exists(Path.Combine(dir, "WinDivert.dll")) || !File.Exists(Path.Combine(dir, "WinDivert64.sys")))
            {
                return ExitFilesMissing;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = preset.Arguments,
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var proc = Process.Start(psi);
                if (proc == null) return ExitFailed;

                int error = WaitUntilWorking(() => !proc.HasExited);
                if (error == ExitDriverBlocked)
                {
                    try { proc.Kill(); proc.WaitForExit(3000); } catch { }
                }
                return error;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                // e.g. 225: antivirus refused to let the file run
                Program.Log($"GoodbyeDpiEngine: cannot launch goodbyedpi.exe: {ex.Message}");
                return ExitFilesMissing;
            }
            catch (Exception ex)
            {
                Program.Log($"GoodbyeDpiEngine: cannot launch goodbyedpi.exe: {ex.Message}");
                return ExitFailed;
            }
        }

        public static (bool Success, string Message) SetEnabledDirect(bool enable, int parentPid = 0, string? modeId = null)
        {
            var preset = string.IsNullOrWhiteSpace(modeId) ? GetActivePreset() : GetPreset(modeId);

            if (enable)
            {
                SaveActiveModeId(preset.Id);

                if (IsRunning())
                {
                    if (parentPid > 0) SpawnWatchdog(parentPid);
                    return (true, $"GoodbyeDPI is already running ({preset.ShortLabel}).");
                }

                if (!StartGoodbyeDpiProcess(preset, out string err))
                {
                    return (false, err);
                }

                if (parentPid > 0)
                {
                    SpawnWatchdog(parentPid);
                }

                return (true, $"GoodbyeDPI started ({preset.ShortLabel}).");
            }
            else
            {
                try
                {
                    KillAllProcessesDirect();
                    return (true, "GoodbyeDPI stopped successfully.");
                }
                catch (Exception ex)
                {
                    return (false, $"Failed to stop GoodbyeDPI: {ex.Message}");
                }
            }
        }

        private static void SpawnWatchdog(int parentPid)
        {
            try
            {
                string? selfExe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(selfExe)) return;

                var psi = new ProcessStartInfo
                {
                    FileName = selfExe,
                    Arguments = $"--goodbyedpi-watch {parentPid}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi)?.Dispose();
            }
            catch (Exception ex)
            {
                Program.Log($"SpawnWatchdog failed: {ex.Message}");
            }
        }

        public static void RunWatchdog(int parentPid)
        {
            Program.Log($"GoodbyeDPI watchdog started for parent PID {parentPid}");
            EventWaitHandle? stopEvt = null;
            EventWaitHandle? reloadEvt = null;
            Process? parentProc = null;
            Process? dpiProc = null;

            try
            {
                try
                {
                    parentProc = Process.GetProcessById(parentPid);
                }
                catch
                {
                    // Parent already exited
                    KillAllProcessesDirect();
                    return;
                }

                while (true)
                {
                    if (stopEvt == null)
                    {
                        try
                        {
                            stopEvt = EventWaitHandle.OpenExisting(GetStopEventName(parentPid));
                        }
                        catch { }
                    }

                    if (reloadEvt == null)
                    {
                        try
                        {
                            reloadEvt = EventWaitHandle.OpenExisting(GetReloadEventName(parentPid));
                        }
                        catch { }
                    }

                    if (stopEvt != null && reloadEvt != null)
                    {
                        int signaled = WaitHandle.WaitAny(new WaitHandle[] { stopEvt, reloadEvt }, 200);
                        if (signaled == 0)
                        {
                            Program.Log("Watchdog received stop signal.");
                            break;
                        }
                        if (signaled == 1)
                        {
                            var newPreset = GetActivePreset();
                            Program.Log($"Watchdog received reload signal. Switching to mode '{newPreset.Id}' ({newPreset.Arguments}).");
                            dpiProc?.Dispose();
                            dpiProc = null;
                            KillGoodbyeDpiProcessOnly();
                            StartGoodbyeDpiProcess(newPreset, out _);
                            continue;
                        }
                    }
                    else
                    {
                        if (stopEvt != null && stopEvt.WaitOne(200))
                        {
                            Program.Log("Watchdog received stop signal.");
                            break;
                        }

                        if (reloadEvt != null && reloadEvt.WaitOne(0))
                        {
                            var newPreset = GetActivePreset();
                            Program.Log($"Watchdog received reload signal. Switching to mode '{newPreset.Id}' ({newPreset.Arguments}).");
                            dpiProc?.Dispose();
                            dpiProc = null;
                            KillGoodbyeDpiProcessOnly();
                            StartGoodbyeDpiProcess(newPreset, out _);
                            continue;
                        }
                    }

                    if (parentProc.WaitForExit(stopEvt == null ? 200 : 0))
                    {
                        Program.Log($"Parent GUI (PID {parentPid}) exited. Stopping GoodbyeDPI.");
                        break;
                    }

                    if (dpiProc == null || dpiProc.WaitForExit(0))
                    {
                        dpiProc?.Dispose();
                        dpiProc = null;

                        var procs = Process.GetProcessesByName(ProcessName);
                        if (procs.Length == 0)
                        {
                            Program.Log("GoodbyeDPI is no longer running. Watchdog exiting.");
                            break;
                        }

                        dpiProc = procs[0];
                        for (int i = 1; i < procs.Length; i++) procs[i].Dispose();
                    }
                }

                KillAllProcessesDirect();
            }
            catch (Exception ex)
            {
                Program.Log($"RunWatchdog exception: {ex.Message}");
                try { KillAllProcessesDirect(); } catch { }
            }
            finally
            {
                dpiProc?.Dispose();
                stopEvt?.Dispose();
                reloadEvt?.Dispose();
                parentProc?.Dispose();
            }
        }

        private static void KillGoodbyeDpiProcessOnly()
        {
            var procs = Process.GetProcessesByName(ProcessName);
            foreach (var p in procs)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch
                {
                    // Process may have already exited or access denied
                }
                finally
                {
                    p.Dispose();
                }
            }
        }

        private static void KillAllProcessesDirect()
        {
            KillGoodbyeDpiProcessOnly();

            // Only our driver: plain "WinDivert" is version 2.x, used by other tools such as zapret
            try
            {
                using var sc = Process.Start(new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = $"stop {DriverService}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                sc?.WaitForExit(1500);
            }
            catch { }
        }
    }
}
