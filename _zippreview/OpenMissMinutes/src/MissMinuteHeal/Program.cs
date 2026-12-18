using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Program
{
    private static readonly string AppDir = ResolveAppDir();
    private const string CompanionSetting = "ShowDesktopCompanion";

    private static readonly string LocalDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet");
    private static readonly string LogPath = Path.Combine(LocalDir, "heal.log");
    private static readonly string FramesDir = Path.Combine(LocalDir, "frames_new");

    // Gateway auto-heal state. OpenClaw updates its gateway package often; each update
    // needs the isolated-session helper staged again and the gateway restarted.
    private static readonly string GatewayVersionPath = Path.Combine(LocalDir, "gateway-version.txt");
    private static DateTime _lastGatewayCheckUtc = DateTime.MinValue;
    private static DateTime _lastGatewayAttemptUtc = DateTime.MinValue;
    private static string _gatewayStatus = "";
    private static string _gatewayLogged = "";

    // Find the OpenClaw desktop tray install folder.
    // Order: OPENCLAW_TRAY_DIR env var, common install paths, then a shallow search of the drives.
    private static string ResolveAppDir()
    {
        string fromEnv = Environment.GetEnvironmentVariable("OPENCLAW_TRAY_DIR");
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(Path.Combine(fromEnv, "OpenClaw.Tray.WinUI.exe")))
            return fromEnv;

        string[] candidates =
        {
            @"D:\OpenClawTray",
            @"C:\OpenClawTray",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenClawTray"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenClawTray"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenClawTray"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenClawTray")
        };
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "OpenClaw.Tray.WinUI.exe"))) return candidate;
        }

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                string root = drive.RootDirectory.FullName;
                string direct = Path.Combine(root, "OpenClawTray");
                if (File.Exists(Path.Combine(direct, "OpenClaw.Tray.WinUI.exe"))) return direct;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    if (name.IndexOf("OpenClaw", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (File.Exists(Path.Combine(dir, "OpenClaw.Tray.WinUI.exe"))) return dir;
                }
            }
            catch { }
        }
        return @"D:\OpenClawTray";
    }

    private static int Main(string[] args)
    {
        bool watch = args.Any(a => string.Equals(a, "--watch", StringComparison.OrdinalIgnoreCase));

        if (!watch)
        {
            try
            {
                string summary;
                Heal(true, out summary);
                Console.WriteLine(summary);
                Console.WriteLine(GatewayTick(true, true));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Heal failed: " + ex.Message);
                Log("Heal failed: " + ex);
                return 1;
            }
        }

        bool createdNew;
        using var mutex = new Mutex(true, @"Local\MissMinuteHealWatcher", out createdNew);
        if (!createdNew) return 0;

        Log("Watcher started");
        VoiceSpeaker.Start();
        string lastStatus = "";
        while (true)
        {
            try
            {
                string summary;
                bool changed = Heal(true, out summary);
                if (changed)
                {
                    Log("HEALED: " + summary);
                    lastStatus = summary;
                }
                else if (summary != lastStatus)
                {
                    Log(summary);
                    lastStatus = summary;
                }
            }
            catch (Exception ex)
            {
                string message = "Waiting to heal: " + ex.Message;
                if (message != lastStatus)
                {
                    Log(message);
                    lastStatus = message;
                }
            }
            GatewayTick(false, false);
            Thread.Sleep(10000);
        }
    }

    private static bool Heal(bool restartTray, out string summary)
    {
        var actions = new List<string>();

        string uiPath = Path.Combine(AppDir, "OpenClaw.SetupEngine.UI.dll");
        string depsPath = Path.Combine(AppDir, "OpenClaw.Tray.WinUI.deps.json");
        string trayExe = Path.Combine(AppDir, "OpenClaw.Tray.WinUI.exe");
        string helperSrc = Path.Combine(AppContext.BaseDirectory, "MissMinuteMascot.dll");
        string helperDst = Path.Combine(AppDir, "MissMinuteMascot.dll");

        if (!File.Exists(trayExe)) throw new FileNotFoundException("OpenClaw tray not found", trayExe);
        if (!File.Exists(uiPath)) throw new FileNotFoundException("OpenClaw mascot control not found", uiPath);
        if (!File.Exists(helperSrc)) throw new FileNotFoundException("Miss Minute helper DLL not found", helperSrc);

        bool helperNeedsCopy = !File.Exists(helperDst) || !SameHash(helperSrc, helperDst);
        bool uiNeedsPatch = !IsUiPatched(uiPath);
        bool depsNeedsUpdate = !DepsHealthy(depsPath);
        bool needsRepair = helperNeedsCopy || uiNeedsPatch || depsNeedsUpdate;
        bool trayWasRunning = needsRepair && IsTrayRunning();

        // The tray locks its files while running, so stop it before replacing anything.
        if (trayWasRunning)
        {
            StopTray();
            Thread.Sleep(1800);
        }

        try
        {
            // Keep the helper DLL next to the tray app.
            if (helperNeedsCopy)
            {
                CopyWithRetry(helperSrc, helperDst);
                actions.Add("restored helper DLL");
            }

            // Patch the mascot control if an update replaced it.
            if (uiNeedsPatch)
            {
                string backup = uiPath + ".bak-miss-minute";
                CopyWithRetry(uiPath, backup);
                PatchUi(uiPath, helperSrc);
                actions.Add("patched mascot control");
            }

            if (!IsUiPatched(uiPath))
            {
                throw new InvalidOperationException("Mascot patch check failed after patching");
            }

            // Make sure the runtime knows about the helper DLL.
            if (depsNeedsUpdate && EnsureDeps(depsPath))
            {
                actions.Add("updated tray dependency list");
            }
        }
        catch
        {
            if (trayWasRunning)
            {
                TryStartTray(trayExe);
            }
            throw;
        }

        if (!Directory.Exists(FramesDir) || Directory.GetFiles(FramesDir, "f_*.bin").Length == 0)
        {
            Log("Warning: Miss Minute animation frames are missing from " + FramesDir);
        }

        bool changed = actions.Count > 0;
        if (changed)
        {
            // Only turn the companion back on when a repair happened. This avoids fighting the user's own setting.
            if (EnableCompanionSetting())
            {
                actions.Add("enabled desktop companion");
            }

            if (restartTray && trayWasRunning)
            {
                try
                {
                    StartTray(trayExe);
                    actions.Add("restarted OpenClaw tray");
                }
                catch (Exception ex)
                {
                    actions.Add("tray restart failed: " + ex.Message);
                    Log("Tray restart failed: " + ex);
                }
            }
        }

        summary = changed ? string.Join("; ", actions) : "healthy";
        return changed;
    }

    private static bool IsTrayRunning()
    {
        return Process.GetProcessesByName("OpenClaw.Tray.WinUI").Length > 0;
    }

    private static void StopTray()
    {
        foreach (var p in Process.GetProcessesByName("OpenClaw.Tray.WinUI"))
        {
            try { p.Kill(true); } catch { }
            try { p.WaitForExit(5000); } catch { }
        }
    }

    private static void StartTray(string trayExe)
    {
        var psi = new ProcessStartInfo
        {
            FileName = trayExe,
            Arguments = "--background",
            WorkingDirectory = AppDir,
            UseShellExecute = true
        };
        Process.Start(psi);
    }

    private static void TryStartTray(string trayExe)
    {
        try
        {
            StartTray(trayExe);
        }
        catch (Exception ex)
        {
            Log("Tray restart after failed heal failed: " + ex);
        }
    }

    private static bool IsUiPatched(string dllPath)
    {
        try
        {
            using var asm = AssemblyDefinition.ReadAssembly(dllPath, new ReaderParameters
            {
                InMemory = true,
                ReadSymbols = false
            });
            return asm.MainModule.AssemblyReferences.Any(r => r.Name == "MissMinuteMascot");
        }
        catch
        {
            return false;
        }
    }

    private static void PatchUi(string targetPath, string helperPath)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(AppDir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(helperPath));

        using var target = AssemblyDefinition.ReadAssembly(targetPath, new ReaderParameters
        {
            InMemory = true,
            ReadSymbols = false,
            AssemblyResolver = resolver
        });
        using var helper = AssemblyDefinition.ReadAssembly(helperPath, new ReaderParameters
        {
            InMemory = true,
            ReadSymbols = false,
            AssemblyResolver = resolver
        });

        if (target.MainModule.AssemblyReferences.Any(r => r.Name == "MissMinuteMascot")) return;

        var type = target.MainModule.GetType("OpenClaw.SetupEngine.UI.Controls.OnboardingMascot");
        if (type == null) throw new InvalidOperationException("OnboardingMascot type not found");
        var ctor = type.Methods.FirstOrDefault(m => m.Name == ".ctor" && !m.IsStatic && m.Parameters.Count == 0);
        if (ctor == null) throw new InvalidOperationException("OnboardingMascot constructor not found");

        var helperType = helper.MainModule.GetType("MissMinuteMascot.MascotPatch");
        var install = helperType?.Methods.FirstOrDefault(m => m.Name == "Install" && m.IsStatic && m.Parameters.Count == 1);
        if (install == null) throw new InvalidOperationException("MascotPatch.Install not found in helper");

        var methodRef = target.MainModule.ImportReference(install);
        var il = ctor.Body.GetILProcessor();
        var rets = ctor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
        if (rets.Count == 0) throw new InvalidOperationException("No return found in OnboardingMascot constructor");

        foreach (var ret in rets)
        {
            il.InsertBefore(ret, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(ret, il.Create(OpCodes.Call, methodRef));
        }

        string tempPath = targetPath + ".miss-minute.tmp";
        try
        {
            target.Write(tempPath);
            if (!IsUiPatched(tempPath)) throw new InvalidOperationException("Patched DLL check failed");
            MoveWithRetry(tempPath, targetPath);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    private static bool DepsHealthy(string depsPath)
    {
        if (!File.Exists(depsPath)) return false;
        string text = File.ReadAllText(depsPath);
        JsonNode rootNode = JsonNode.Parse(text);
        if (rootNode is not JsonObject root) throw new InvalidOperationException("Invalid tray dependency list");
        JsonObject target = FindTarget(root);
        string uiKey = target.Select(k => k.Key).FirstOrDefault(k => k.StartsWith("OpenClaw.SetupEngine.UI/", StringComparison.Ordinal));
        if (uiKey == null) return false;
        var uiEntry = target[uiKey]?.AsObject();
        if (uiEntry == null) return false;

        bool hasUiDependency = uiEntry["dependencies"]?["MissMinuteMascot"] != null;
        bool hasTargetEntry = target["MissMinuteMascot/1.0.0"] != null;
        bool hasLibraryEntry = root["libraries"]?["MissMinuteMascot/1.0.0"] != null;
        return hasUiDependency && hasTargetEntry && hasLibraryEntry;
    }

    private static JsonObject FindTarget(JsonObject root)
    {
        string runtimeTarget = root["runtimeTarget"]?["name"]?.GetValue<string>();
        JsonObject targets = root["targets"]?.AsObject();
        if (targets == null) throw new InvalidOperationException("No targets in tray dependency list");

        JsonObject target = null;
        if (!string.IsNullOrEmpty(runtimeTarget) && targets[runtimeTarget] is JsonObject rt) target = rt;
        if (target == null)
        {
            foreach (var kv in targets)
            {
                if (kv.Key.Contains("win-x64") && kv.Value is JsonObject candidate)
                {
                    target = candidate;
                    break;
                }
            }
        }
        if (target == null) throw new InvalidOperationException("No win-x64 target in tray dependency list");
        return target;
    }

    private static bool EnsureDeps(string depsPath)
    {
        if (!File.Exists(depsPath)) throw new FileNotFoundException("Tray dependency list not found", depsPath);

        string text = File.ReadAllText(depsPath);
        JsonNode rootNode = JsonNode.Parse(text);
        if (rootNode is not JsonObject root) throw new InvalidOperationException("Invalid tray dependency list");

        JsonObject target = FindTarget(root);

        string uiKey = target.Select(k => k.Key).FirstOrDefault(k => k.StartsWith("OpenClaw.SetupEngine.UI/", StringComparison.Ordinal));
        if (uiKey == null) throw new InvalidOperationException("SetupEngine.UI entry missing in tray dependency list");
        var uiEntry = target[uiKey]?.AsObject();
        if (uiEntry == null) throw new InvalidOperationException("Invalid SetupEngine.UI entry in tray dependency list");

        bool hasUiDependency = uiEntry["dependencies"]?["MissMinuteMascot"] != null;
        bool hasTargetEntry = target["MissMinuteMascot/1.0.0"] != null;
        bool hasLibraryEntry = root["libraries"]?["MissMinuteMascot/1.0.0"] != null;

        if (hasUiDependency && hasTargetEntry && hasLibraryEntry) return false;

        if (!text.Contains("MissMinuteMascot", StringComparison.Ordinal))
        {
            CopyWithRetry(depsPath, depsPath + ".bak-miss-minute");
        }

        if (uiEntry["dependencies"] is not JsonObject deps)
        {
            deps = new JsonObject();
            uiEntry["dependencies"] = deps;
        }
        deps["MissMinuteMascot"] = "1.0.0";

        if (!hasTargetEntry)
        {
            target["MissMinuteMascot/1.0.0"] = new JsonObject
            {
                ["runtime"] = new JsonObject
                {
                    ["MissMinuteMascot.dll"] = new JsonObject
                    {
                        ["assemblyVersion"] = "1.0.0.0",
                        ["fileVersion"] = "1.0.0.0"
                    }
                }
            };
        }

        if (root["libraries"] is not JsonObject libraries)
        {
            libraries = new JsonObject();
            root["libraries"] = libraries;
        }
        if (!hasLibraryEntry)
        {
            libraries["MissMinuteMascot/1.0.0"] = new JsonObject
            {
                ["type"] = "project",
                ["serviceable"] = false,
                ["sha512"] = ""
            };
        }

        string output = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        string tempPath = depsPath + ".miss-minute.tmp";
        try
        {
            File.WriteAllText(tempPath, output);
            MoveWithRetry(tempPath, depsPath);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
        return true;
    }

    private static bool EnableCompanionSetting()
    {
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OpenClawTray", "settings.json");
        if (!File.Exists(settingsPath)) return false;
        string text = File.ReadAllText(settingsPath);
        string updated = Regex.Replace(
            text,
            "(\"" + CompanionSetting + "\"\\s*:\\s*)false",
            "${1}true");
        if (updated == text) return false;
        File.WriteAllText(settingsPath, updated);
        return true;
    }

    private static bool SameHash(string a, string b)
    {
        try
        {
            return SHA256.HashData(File.ReadAllBytes(a)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(b)));
        }
        catch
        {
            return false;
        }
    }

    private static void CopyWithRetry(string source, string destination)
    {
        Exception last = null;
        for (int i = 0; i < 12; i++)
        {
            try
            {
                File.Copy(source, destination, true);
                return;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                last = ex;
                Thread.Sleep(500);
            }
        }
        throw last ?? new IOException("Copy failed");
    }

    private static void MoveWithRetry(string source, string destination)
    {
        Exception last = null;
        for (int i = 0; i < 12; i++)
        {
            try
            {
                File.Move(source, destination, true);
                return;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                last = ex;
                Thread.Sleep(500);
            }
        }
        throw last ?? new IOException("Move failed");
    }

    private sealed class CliResult
    {
        public int Exit;
        public string Out;
        public string Err;
    }

    private static string GatewayTick(bool force, bool logHealthy)
    {
        DateTime now = DateTime.UtcNow;
        if (!force)
        {
            if ((now - _lastGatewayCheckUtc).TotalSeconds < 30) return _gatewayStatus;
            if ((now - _lastGatewayAttemptUtc).TotalSeconds < 60) return _gatewayStatus;
        }
        _lastGatewayCheckUtc = now;

        string clawctl = FindClawctl();
        if (clawctl == null)
        {
            _gatewayStatus = "gateway auto-heal waiting: clawctl not found";
            GatewayLogOnce(_gatewayStatus);
            return _gatewayStatus;
        }

        string version = ReadGatewayVersion(clawctl);
        string savedVersion = ReadGatewayVersionFile();
        bool versionChanged = !string.IsNullOrEmpty(version) && !string.IsNullOrEmpty(savedVersion) && version != savedVersion;

        CliResult status = RunClawctl(clawctl, "gateway-service status --json", 60000);
        bool statusOk = status.Exit == 0 && IsJsonOk(status.Out);

        if (statusOk && !versionChanged)
        {
            if (!string.IsNullOrEmpty(version) && version != savedVersion) SaveGatewayVersion(version);
            if (logHealthy) GatewayLogOnce("gateway healthy");
            _gatewayStatus = "gateway healthy";
            return _gatewayStatus;
        }

        _lastGatewayAttemptUtc = DateTime.UtcNow;
        var actions = new List<string>();

        // Stage the isolated-session helper again for the installed package version.
        CliResult setup = RunClawctl(clawctl, "setup", 300000);
        actions.Add(setup.Exit == 0 ? "refreshed helper" : "setup exited " + setup.Exit);

        // Restart so the gateway runs from the new package.
        CliResult restart = RunClawctl(clawctl, "gateway-service restart --json", 180000);
        if (restart.Exit == 0 && IsJsonOk(restart.Out))
        {
            actions.Add("restarted gateway");
        }
        else
        {
            CliResult start = RunClawctl(clawctl, "gateway-service start --json", 180000);
            actions.Add(start.Exit == 0 && IsJsonOk(start.Out) ? "started gateway" : "restart failed (exit " + restart.Exit + ")");
        }

        CliResult verify = RunClawctl(clawctl, "gateway-service status --json", 60000);
        if (verify.Exit == 0 && IsJsonOk(verify.Out))
        {
            if (!string.IsNullOrEmpty(version)) SaveGatewayVersion(version);
            actions.Add("verified");
            _gatewayStatus = "gateway healthy";
            _gatewayLogged = _gatewayStatus;
            Log("GATEWAY HEALED: " + string.Join("; ", actions));
            return _gatewayStatus;
        }

        actions.Add("still not ready");
        _gatewayStatus = "gateway repair failed: " + string.Join("; ", actions);
        _gatewayLogged = _gatewayStatus;
        Log("GATEWAY HEAL FAILED: " + string.Join("; ", actions));
        return _gatewayStatus;
    }

    private static void GatewayLogOnce(string message)
    {
        if (message == _gatewayLogged) return;
        _gatewayLogged = message;
        Log(message);
    }

    private static string FindClawctl()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string alias = Path.Combine(local, "Microsoft", "WindowsApps", "clawctl.exe");
        return File.Exists(alias) ? alias : null;
    }

    private static CliResult RunClawctl(string clawctl, string arguments, int timeoutMs)
    {
        var result = new CliResult();
        var psi = new ProcessStartInfo
        {
            FileName = clawctl,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = new Process { StartInfo = psi };
        var outBuilder = new System.Text.StringBuilder();
        var errBuilder = new System.Text.StringBuilder();
        process.OutputDataReceived += (s, e) => { if (e.Data != null) outBuilder.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuilder.AppendLine(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(true); } catch { }
            result.Exit = -1;
            result.Out = outBuilder.ToString();
            result.Err = "timeout";
            return result;
        }
        process.WaitForExit();
        result.Exit = process.ExitCode;
        result.Out = outBuilder.ToString();
        result.Err = errBuilder.ToString();
        return result;
    }

    private static string ReadGatewayVersion(string clawctl)
    {
        CliResult r = RunClawctl(clawctl, "--version", 30000);
        string text = (r.Out ?? "") + "\n" + (r.Err ?? "");
        string package = Regex.Match(text, @"Package:\s*([0-9][0-9A-Za-z\.\-]*)").Groups[1].Value;
        string payload = Regex.Match(text, @"Payload:\s*([0-9][0-9A-Za-z\.\-]*)").Groups[1].Value;
        if (package.Length == 0 && payload.Length == 0)
        {
            package = Regex.Match(text, @"clawctl\s+([0-9][0-9A-Za-z\.\-]*)").Groups[1].Value;
        }
        if (package.Length == 0 && payload.Length == 0) return null;
        return package + "|" + payload;
    }

    private static string ReadGatewayVersionFile()
    {
        try { return File.Exists(GatewayVersionPath) ? File.ReadAllText(GatewayVersionPath).Trim() : ""; }
        catch { return ""; }
    }

    private static void SaveGatewayVersion(string version)
    {
        try
        {
            Directory.CreateDirectory(LocalDir);
            File.WriteAllText(GatewayVersionPath, version);
        }
        catch { }
    }

    private static bool IsJsonOk(string text)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (JsonNode.Parse(text) is JsonObject obj &&
                obj["ok"] is JsonValue ok &&
                ok.TryGetValue<bool>(out bool value))
            {
                return value;
            }
        }
        catch { }
        return false;
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(LocalDir);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
        }
        catch { }
    }
}
