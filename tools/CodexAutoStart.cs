using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// Per-user, windowless companion launcher. It observes application identity only;
// the existing session relay continues to own chat discovery and task states.
internal static class CodexAutoStart
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static string Argument(string[] args, string key)
    {
        int index = Array.IndexOf(args, key);
        if (index < 0 || index + 1 >= args.Length) throw new ArgumentException(key);
        return Path.GetFullPath(args[index + 1]);
    }

    static string Hash(string value)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value.ToLowerInvariant())))
                .Replace("-", "").Substring(0, 24);
    }

    static List<string> Clients(int session)
    {
        var clients = new List<string>();
        foreach (string name in new[] { "ChatGPT", "Codex" })
        foreach (var process in Process.GetProcessesByName(name))
        using (process)
        try
        {
            if (process.SessionId != session || process.MainWindowHandle == IntPtr.Zero) continue;
            string executable = process.MainModule.FileName;
            // Distinguish the Codex Store application from unrelated ChatGPT apps
            // and from headless codex CLI/app-server/sandbox child processes.
            string package = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WindowsApps", "OpenAI.Codex_");
            if (!executable.StartsWith(package, StringComparison.OrdinalIgnoreCase)) continue;
            clients.Add(process.Id + ":" + process.StartTime.ToUniversalTime().Ticks);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        clients.Sort(StringComparer.Ordinal);
        return clients;
    }

    static int PetPid(string runtime)
    {
        string expected = Path.Combine(runtime, "启动小龙娘.exe");
        foreach (var process in Process.GetProcessesByName("启动小龙娘"))
        using (process)
        try
        {
            if (String.Equals(process.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase))
                return process.Id;
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        return 0;
    }

    static void Report(string path, object value)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(temporary, Json.Serialize(value), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { } }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string runtime = Argument(args, "--runtime");
        string report = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "自动启动状态.json");
        string launcher = Path.Combine(runtime, "会话联动", "启动当前会话联动.exe");
        if (!File.Exists(launcher)) return 2;
        bool owned;
        using (var singleton = new Mutex(true, "Local\\WhiteDragon.CodexAutoStart." + Hash(runtime), out owned))
        {
            if (!owned) return 0;
            try
            {
                int session = Process.GetCurrentProcess().SessionId;
                string previous = "", state = "waiting_for_codex", error = null;
                int launches = 0;
                int? launcherExit = null;
                DateTime started = DateTime.UtcNow, lastReport = DateTime.MinValue;
                DateTime retry = DateTime.MaxValue;
                while (true)
                {
                    DateTime now = DateTime.UtcNow;
                    List<string> clients = Clients(session);
                    string current = String.Join(",", clients.ToArray());
                    bool changed = current != previous;
                    if (changed)
                    {
                        previous = current;
                        // Closing the pet manually is respected for this Codex
                        // process. A newly opened Codex process starts it again.
                        retry = current.Length == 0 ? DateTime.MaxValue : now;
                        state = current.Length == 0 ? "waiting_for_codex" : "codex_detected";
                        lastReport = DateTime.MinValue;
                    }
                    if (current.Length != 0 && now >= retry)
                    {
                        retry = DateTime.MaxValue;
                        error = null;
                        try
                        {
                            using (var launch = Process.Start(new ProcessStartInfo(launcher)
                            {
                                WorkingDirectory = runtime, UseShellExecute = false, CreateNoWindow = true
                            }))
                            {
                                launches++;
                                if (!launch.WaitForExit(20000)) throw new TimeoutException("Session launcher did not exit");
                                launcherExit = launch.ExitCode;
                                if (launcherExit != 0) throw new InvalidOperationException("Session launcher failed: " + launcherExit);
                            }
                            state = "companion_started";
                        }
                        catch (Exception exception)
                        {
                            error = exception.GetType().Name;
                            state = "launch_failed";
                            retry = DateTime.UtcNow.AddMinutes(1);
                        }
                        lastReport = DateTime.MinValue;
                    }
                    if (now - lastReport >= TimeSpan.FromSeconds(30))
                    {
                        Report(report, new {
                            started_utc = started.ToString("o"), updated_utc = DateTime.UtcNow.ToString("o"),
                            watcher_pid = Process.GetCurrentProcess().Id, state = state,
                            codex_processes = clients, pet_pid = PetPid(runtime), runtime = runtime,
                            launches = launches, launcher_exit_code = launcherExit, error = error,
                            poll_seconds = 2, manual_close_respected = true,
                            scope = "Codex application launch only; existing project session configuration is preserved"
                        });
                        lastReport = DateTime.UtcNow;
                    }
                    Thread.Sleep(2000);
                }
            }
            finally { singleton.ReleaseMutex(); }
        }
    }
}
