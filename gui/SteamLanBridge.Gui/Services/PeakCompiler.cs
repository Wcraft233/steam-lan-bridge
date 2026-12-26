using System.Diagnostics;

namespace SteamLanBridge.Gui;

internal static class PeakCompiler
{
    public const string Plugin = "SteamLanBridge.Peak.dll";

    public static void Build(GameEntry game, string basePlugin, string staging)
    {
        string home = Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!;
        string managed = Path.Combine(home, "PEAK_Data", "Managed");
        string core = Path.Combine(home, "BepInEx", "core");
        string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        string[] libraries = ["mscorlib", "System", "System.Core", "netstandard", "UnityEngine.CoreModule",
            "UnityEngine", "PhotonUnityNetworking", "PhotonRealtime", "Photon3Unity3D"];
        var refs = libraries.Select(name => Path.Combine(managed, name + ".dll"))
            .Append(Path.Combine(core, "BepInEx.dll")).Append(Path.Combine(core, "0Harmony.dll")).Append(basePlugin);
        var start = new ProcessStartInfo(compiler) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            WorkingDirectory = Path.GetFullPath(staging)
        };
        foreach (string arg in new[] { "/noconfig", "/nostdlib+", "/nologo", "/target:library", "/optimize+", "/out:" + Plugin })
            start.ArgumentList.Add(arg);
        foreach (string file in refs) {
            if (!File.Exists(file)) throw new InvalidOperationException(I18n.Get("NeedBep") + " " + Path.GetFileName(file));
            start.ArgumentList.Add("/reference:" + Path.GetFullPath(file));
        }
        string source = "Peak-" + Guid.NewGuid().ToString("N") + ".cs";
        string path = Path.Combine(staging, source);
        start.ArgumentList.Add(source);
        try {
            using (var input = typeof(PeakCompiler).Assembly.GetManifestResourceStream(source)!)
            using (var output = File.Create(path)) input.CopyTo(output);
            if (!File.Exists(compiler)) throw new InvalidOperationException(I18n.Get("PeakBuildFailed") + " " + compiler);
            using var process = Process.Start(start) ?? throw new InvalidOperationException(I18n.Get("PeakBuildFailed"));
            var result = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(30000)) {
                process.Kill();
                throw new InvalidOperationException(I18n.Get("PeakBuildFailed"));
            }
            if (process.ExitCode != 0)
                throw new InvalidOperationException(I18n.Get("PeakBuildFailed") + Environment.NewLine + result.GetAwaiter().GetResult());
        }
        catch (System.ComponentModel.Win32Exception ex) {
            throw new InvalidOperationException(I18n.Get("PeakBuildFailed") + " " + ex.Message, ex);
        }
        finally { File.Delete(path); }
    }
}
