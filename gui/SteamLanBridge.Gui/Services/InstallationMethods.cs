namespace SteamLanBridge.Gui;

public static partial class ModInstaller
{
    public static ModLoaderKind InstalledMethod(GameEntry game)
    {
        if (game.LoaderName == ProxyFileName || IsAutoInjectReady(game)) return ModLoaderKind.None;
        return ModLoaderDetector.Installed(game)?.Kind ?? ModLoaderDetector.Detect(game)?.Kind ?? ModLoaderKind.None;
    }

    private static ModLoaderInfo? ResolveMethod(GameEntry game, ModLoaderKind method) =>
        method == ModLoaderKind.None ? null :
        ModLoaderDetector.Available(game).FirstOrDefault(x => x.Kind == method)
            ?? throw new InvalidOperationException(I18n.Get("UnsupportedLoader"));

    private static IEnumerable<string> MethodPaths(GameEntry game, ModLoaderInfo? loader)
    {
        if (loader == null) return [AutoInjectProxyPath(game), AutoInjectPointerPath(game)];
        return InstalledFiles(game, loader.Kind).Append(DllFileName).Append(AutoInjectPointerFileName)
            .Select(name => Path.Combine(loader.PluginDirectory, name));
    }

    public static IReadOnlyDictionary<ModLoaderKind, string> Methods(GameEntry game)
    {
        Dictionary<ModLoaderKind, string> result = new();
        if (!game.CanInstall) return result;
        foreach (var loader in ModLoaderDetector.Available(game))
        {
            if ((loader.Name == game.LoaderName && IsOurAutoInjectPointer(
                    Path.Combine(loader.PluginDirectory, AutoInjectPointerFileName), game.InstallDir)) ||
                !MethodPaths(game, loader).Any(Path.Exists))
                result.Add(loader.Kind, loader.Name);
        }
        if (IsAutoInjectReady(game) || !MethodPaths(game, null).Any(Path.Exists))
            result.Add(ModLoaderKind.None, ProxyFileName);
        return result;
    }

    // Keep the native installation, user configuration and diagnostics intact when
    // changing the loader. A failure restores the old entry files on their own drive.
    public static void SwitchMethod(GameEntry game, ModLoaderKind method, string payloadRoot)
    {
        if (!game.IsInstalled || !game.CanInstall || ModVersioning.IsUpgradeAvailable(game) ||
            PeInspector.Inspect(game.ExecutablePath) != game.Bitness)
            throw new InvalidOperationException(I18n.Get("MissingAutoFiles"));
        var old = InstalledMethod(game);
        if (old == method) return;
        var previous = ResolveMethod(game, old);
        var next = ResolveMethod(game, method);
        string pointer = previous == null ? AutoInjectPointerPath(game) :
            Path.Combine(previous.PluginDirectory, AutoInjectPointerFileName);
        if (!IsOurAutoInjectPointer(pointer, game.InstallDir))
            throw new InvalidOperationException(I18n.Get("MissingAutoFiles"));
        string[] paths = MethodPaths(game, next).ToArray();
        if (paths.Any(path => File.Exists(path) || Directory.Exists(path)) ||
            (next?.Kind == ModLoaderKind.BepInEx5 && File.Exists(Path.Combine(next.PluginDirectory, PhotonCompiler.Plugin))))
            throw new InvalidOperationException(I18n.Get(next == null ? "ProxyConflict" : "LoaderConflict"));

        string source = Path.Combine(payloadRoot, PayloadArch(game.Bitness));
        if (next != null && !LoaderPayloadExists(next, source))
            throw new FileNotFoundException(I18n.Format("MissingPayload", next.Name));
        if (next == null && !File.Exists(Path.Combine(source, ProxyFileName)))
            throw new FileNotFoundException(I18n.Format("MissingProxy", ProxyFileName));

        if (next?.Kind == ModLoaderKind.BepInEx5 && Compatibility.Current.Match(game) is
            { Transport: "PhotonPUN" } profile && (!profile.DetectedLocally || game.PhotonDirect || HasPhotonPlugin(game)))
            PhotonCompiler.Build(game, Path.Combine(LoaderSource(next, source), BepInExPluginFileName), game.InstallDir!);

        paths = MethodPaths(game, next).ToArray();
        string oldName = game.LoaderName;
        using (var transaction = new UninstallTransaction())
        {
            foreach (string file in MethodPaths(game, previous)) transaction.Remove(file);
            try
            {
                if (next == null) InstallVersionProxy(game, source);
                else InstallLoaderPlugin(game, next, source);
                game.LoaderName = next?.Name ?? ProxyFileName;
                PrepareRuntimeConfig(game);
                transaction.Commit();
            }
            catch
            {
                game.LoaderName = oldName;
                foreach (string file in paths) if (File.Exists(file)) File.Delete(file);
                throw;
            }
        }
        if (previous != null) {
            if (previous.Kind == ModLoaderKind.UE4SS)
                UninstallTransaction.DeleteIfEmpty(Path.Combine(previous.PluginDirectory, "Scripts"));
            UninstallTransaction.DeleteIfEmpty(previous.PluginDirectory);
        }
    }
}
