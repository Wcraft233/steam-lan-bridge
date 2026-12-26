using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace SteamLanBridge.Gui;

public static class PhotonSupport
{
    // Inspect public SDK metadata without loading the game's assemblies into the manager.
    public static string? ManagedDirectory(GameEntry game)
    {
        if (!game.CanInstall) return null;
        try
        {
            string exe = Path.GetFullPath(game.ExecutablePath);
            string home = Path.GetDirectoryName(exe)!;
            string data = Path.Combine(home, Path.GetFileNameWithoutExtension(exe) + "_Data");
            string managed = Path.Combine(data, "Managed");
            if (!Directory.Exists(managed) || Directory.Exists(Path.Combine(data, "il2cpp_data")) ||
                File.Exists(Path.Combine(home, "GameAssembly.dll"))) return null;
            foreach (string library in new[] { "UnityEngine.CoreModule", "UnityEngine", "mscorlib", "System", "System.Core", "netstandard" })
                if (!File.Exists(Path.Combine(managed, library + ".dll"))) return null;

            bool HasType(string assembly, string ns, string name)
            {
                string path = Path.Combine(managed, assembly + ".dll");
                if (!File.Exists(path)) return false;
                using var stream = File.OpenRead(path);
                using var pe = new PEReader(stream);
                if (!pe.HasMetadata) return false;
                var metadata = pe.GetMetadataReader();
                if (!metadata.IsAssembly || !metadata.StringComparer.Equals(metadata.GetAssemblyDefinition().Name, assembly))
                    return false;
                foreach (var handle in metadata.TypeDefinitions)
                {
                    var type = metadata.GetTypeDefinition(handle);
                    if (metadata.StringComparer.Equals(type.Name, name) && metadata.StringComparer.Equals(type.Namespace, ns))
                        return true;
                }
                return false;
            }

            return HasType("PhotonUnityNetworking", "Photon.Pun", "PhotonNetwork") &&
                   HasType("PhotonRealtime", "Photon.Realtime", "LoadBalancingClient") &&
                   HasType("Photon3Unity3D", "ExitGames.Client.Photon", "Protocol18") ? managed : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException)
        {
            return null;
        }
    }

    internal static GameProfile? Detect(GameEntry game)
    {
        if (ManagedDirectory(game) == null) return null;
        return new GameProfile(game.SteamAppId ?? "", game.Name, Path.GetFileName(game.ExecutablePath),
            "PhotonPUN", "BepInEx 5", ["Photon.Realtime.LoadBalancingClient.OpRaiseEvent",
            "Photon.Realtime.LoadBalancingClient.EventReceived"], "auto", 1000) { DetectedLocally = true };
    }
}

public static partial class ModInstaller
{
    private static bool HasPhotonPlugin(GameEntry game) =>
        game.IsInstalled && File.Exists(Path.Combine(game.InstallDir!, PhotonCompiler.Plugin));

    // On an unlisted title the extra plugin is built only after the user asks
    // for PUN direct play or diagnostics, never just because the SDK is present.
    private static void EnsurePhotonPlugin(GameEntry game)
    {
        if (HasPhotonPlugin(game)) return;
        var loader = ModLoaderDetector.Installed(game);
        if (loader?.Kind != ModLoaderKind.BepInEx5 ||
            !IsOurAutoInjectPointer(Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName), game.InstallDir))
            throw new InvalidOperationException(I18n.Get("NeedBep"));
        string destination = Path.Combine(loader.PluginDirectory, PhotonCompiler.Plugin);
        if (Path.Exists(destination)) throw new InvalidOperationException(I18n.Get("LoaderConflict"));
        string stage = Path.Combine(game.InstallDir!, ".pun-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            PhotonCompiler.Build(game, Path.Combine(loader.PluginDirectory, BepInExPluginFileName), stage);
            string built = Path.Combine(stage, PhotonCompiler.Plugin);
            File.Copy(built, destination);
            try { File.Move(built, Path.Combine(game.InstallDir!, PhotonCompiler.Plugin)); }
            catch { File.Delete(destination); throw; }
        }
        finally { Directory.Delete(stage, true); }
    }
}
