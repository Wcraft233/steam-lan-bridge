using MelonLoader;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: MelonInfo(typeof(SteamLanBridge.MelonLoader.Plugin), "SteamLanBridge", "0.18.0", "Wcraft233")]

namespace SteamLanBridge.MelonLoader;

public sealed class Plugin : MelonMod
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string path);

    public override void OnInitializeMelon()
    {
        string? location = typeof(Plugin).Assembly.Location;
        string directory = string.IsNullOrWhiteSpace(location)
            ? Path.Combine(Environment.CurrentDirectory, "Mods", "SteamLanBridge")
            : Path.GetDirectoryName(location)!;
        string nativePath = Path.Combine(directory, "SteamLanBridge.dll");
        string configPath = Path.Combine(directory, "slb_config.ini");
        if (!File.Exists(nativePath))
        {
            MelonLogger.Error("SteamLanBridge.dll missing next to the MelonLoader mod. Use the x64 or Win32 package matching the game.");
            return;
        }
        if (File.Exists(configPath)) Environment.SetEnvironmentVariable("SLB_CONFIG", configPath);
        IntPtr module = LoadLibraryW(nativePath);
        if (module == IntPtr.Zero)
        {
            MelonLogger.Error("SteamLanBridge native core failed to load. Win32 error: " + Marshal.GetLastWin32Error());
            return;
        }
        MelonLogger.Msg("SteamLanBridge native core loaded: " + nativePath);
    }
}
