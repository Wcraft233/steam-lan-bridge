using BepInEx;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SteamLanBridge.BepInEx5;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.wcraft.steamlanbridge.bepinex5";
    public const string PluginName = "SteamLanBridge";
    public const string PluginVersion = "0.11.0";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string path);

    private void Awake()
    {
        string directory = Path.GetDirectoryName(Info.Location) ?? Path.Combine(Paths.PluginPath, "SteamLanBridge");
        string nativePath = Path.Combine(directory, "SteamLanBridge.dll");
        string configPath = Path.Combine(directory, "slb_config.ini");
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
        Logger.LogInfo("SteamLanBridge native core loaded: " + nativePath);
    }
}
