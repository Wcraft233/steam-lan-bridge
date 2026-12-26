using System.Diagnostics;

namespace SteamLanBridge.Gui;

internal static class PhotonCompiler
{
    public const string LegacyPlugin = "SteamLanBridge.Peak.dll";
    public const string Plugin = "SteamLanBridge.PhotonPun.dll";

    public static void Build(GameEntry game, string basePlugin, string staging)
    {
        string home = Path.GetDirectoryName(Path.GetFullPath(game.ExecutablePath))!;
        string managed = PhotonSupport.ManagedDirectory(game)
            ?? throw new InvalidOperationException(I18n.Get("PhotonMissing"));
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
        string source = "Photon-" + Guid.NewGuid().ToString("N") + ".cs";
        string path = Path.Combine(staging, source);
        start.ArgumentList.Add(source);
        try {
            using (var input = typeof(PhotonCompiler).Assembly.GetManifestResourceStream("PhotonPun.cs")
                ?? throw new InvalidOperationException(I18n.Get("PhotonBuildFailed")))
            using (var output = File.Create(path)) input.CopyTo(output);
            if (!File.Exists(compiler)) throw new InvalidOperationException(I18n.Get("PhotonBuildFailed") + " " + compiler);
            using var process = Process.Start(start) ?? throw new InvalidOperationException(I18n.Get("PhotonBuildFailed"));
            var result = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(30000)) {
                process.Kill();
                throw new InvalidOperationException(I18n.Get("PhotonBuildFailed"));
            }
            if (process.ExitCode != 0)
                throw new InvalidOperationException(I18n.Get("PhotonBuildFailed") + Environment.NewLine + result.GetAwaiter().GetResult());
        }
        catch (System.ComponentModel.Win32Exception ex) {
            throw new InvalidOperationException(I18n.Get("PhotonBuildFailed") + " " + ex.Message, ex);
        }
        finally { File.Delete(path); }
    }
}
