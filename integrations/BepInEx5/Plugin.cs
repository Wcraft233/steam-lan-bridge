using BepInEx;
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SteamLanBridge.BepInEx5;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.wcraft.steamlanbridge.bepinex5";
    public const string PluginName = "SteamLanBridge";
    public const string PluginVersion = "0.26.8";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string path);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NetworkWarnings(int flags);
    private static NetworkWarnings? warnings;
    public static void ReportNetwork(int flags) => warnings?.Invoke(flags);

    public static string ConfigPath { get; private set; } = "";
    private static string[] configLines = Array.Empty<string>();
    private static string tracePath = "";
    private static readonly object TraceLock = new();
    private static readonly Regex Frame = new(@"^[ \t]*(?:at[ \t]+)?((?:Photon|ExitGames|Steamworks|Epic\.OnlineServices|UnityEngine\.Networking|Unity\.Netcode|Mirror|FishNet)\.[\w.<>+]{1,160}(?::[\w<>]+)?)[ \t]*\(", RegexOptions.Multiline);

    public static string Setting(string section, string key)
    {
        bool inside = false;
        string value = "";
        foreach (string row in configLines) {
            string line = row.Trim();
            if (line.StartsWith("[")) inside = line.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase);
            int eq = line.IndexOf('=');
            if (inside && eq > 0 && line.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                value = line.Substring(eq + 1).Trim().Trim('"');
        }
        return value;
    }

    public static bool IsOn(string section, string key)
    {
        string value = Setting(section, key).ToLowerInvariant();
        return value == "true" || value == "yes" || value == "1" || value == "on";
    }

    public static void Trace(string chain)
    {
        if (tracePath.Length == 0) return;
        try {
            lock (TraceLock) {
                if (File.Exists(tracePath) && new FileInfo(tracePath).Length > 2000000) File.WriteAllText(tracePath, "");
                File.AppendAllText(tracePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + " SLB-DIAG " + chain + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException) { }
    }

    private static void Observe(string message, string stack, UnityEngine.LogType type)
    {
        if (string.IsNullOrEmpty(stack)) return;
        string[] names = Frame.Matches(stack).Cast<Match>().Where(m => m.Groups[1].Length <= 180)
            .Take(16).Select(m => m.Groups[1].Value.Replace(':', '.')).Reverse().ToArray();
        if (names.Length > 0) Trace("Unity > " + string.Join(" > ", names));
    }

    private void OnDestroy() => UnityEngine.Application.logMessageReceivedThreaded -= Observe;

    private void Awake()
    {
        string directory = Path.GetDirectoryName(Info.Location) ?? Path.Combine(Paths.PluginPath, "SteamLanBridge");
        string nativePath = Path.Combine(directory, "SteamLanBridge.dll");
        string configPath = Path.Combine(directory, "slb_config.ini");
        string pointer = Path.Combine(directory, "slb_auto.txt");
        if (File.Exists(pointer)) {
            string[] lines = File.ReadAllLines(pointer);
            string? target = lines.FirstOrDefault(line => line.StartsWith("CONFIG=", StringComparison.Ordinal));
            if (lines.FirstOrDefault() == "SLB_AUTO_V1" && target != null) configPath = target.Substring(7);
        }
        ConfigPath = configPath;
        // Snapshot before the native core consumes the single-launch file. The PEAK
        // plugin reads the same options later, after its BepInEx dependency loads.
        string pending = configPath + ".slb-launch";
        if (File.Exists(pending) && new FileInfo(pending).Length <= 65536) {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(pending);
            if (age >= TimeSpan.Zero && age <= TimeSpan.FromMinutes(5)) {
                string[] candidate = File.ReadAllLines(pending);
                if (candidate.FirstOrDefault() == "# SteamLanBridge (GUI)") configLines = candidate;
            }
        }
        if (configLines.Length == 0 && File.Exists(configPath)) configLines = File.ReadAllLines(configPath);
        if (IsOn("diagnostics", "enabled")) {
            string log = Setting("bridge", "log_file");
            string root = Path.GetDirectoryName(configPath) ?? directory;
            tracePath = Path.Combine(root, Path.GetDirectoryName(log) ?? "", "slb_calls.log");
            UnityEngine.Application.logMessageReceivedThreaded += Observe;
        }
        if (!File.Exists(nativePath))
        {
            Logger.LogError("SteamLanBridge.dll missing next to the plugin. Use the x64 or Win32 package matching the game.");
            return;
        }
        if (File.Exists(configPath)) Environment.SetEnvironmentVariable("SLB_CONFIG", configPath);
        IntPtr module = LoadLibraryW(nativePath);
        if (module == IntPtr.Zero)
        {
            Logger.LogError("SteamLanBridge native core failed to load. Win32 error: " + Marshal.GetLastWin32Error());
            return;
        }
        var report = GetProcAddress(module, "SlbNetworkWarnings");
        if (report == IntPtr.Zero && IntPtr.Size == 4) report = GetProcAddress(module, "_SlbNetworkWarnings");
        if (report != IntPtr.Zero)
            warnings = (NetworkWarnings)Marshal.GetDelegateForFunctionPointer(report, typeof(NetworkWarnings));
        Logger.LogInfo("SteamLanBridge native core loaded: " + nativePath);
    }
}
