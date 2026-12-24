using System.Diagnostics;
using System.Text;

namespace SteamLanBridge.Gui;

/// <summary>
/// Extension point for engine-specific adapters. New probes can be registered
/// without changing the game library or installer.
/// </summary>
public interface IEngineProbe
{
    string? Detect(string executablePath);
}

public sealed class EngineDetector
{
    private readonly IReadOnlyList<IEngineProbe> _probes;

    public EngineDetector()
        : this(new IEngineProbe[] { new UnityEngineProbe(), new UnrealEngineProbe(), new GodotEngineProbe() })
    {
    }

    public EngineDetector(IEnumerable<IEngineProbe> probes)
    {
        _probes = probes.ToList();
    }

    public string Detect(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath)) return "未识别";
        foreach (IEngineProbe probe in _probes)
        {
            try
            {
                string? result = probe.Detect(executablePath);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch (IOException)
            {
                // A probe is optional metadata; a failed probe falls through to the next one.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return "未识别";
    }

    private sealed class UnityEngineProbe : IEngineProbe
    {
        public string? Detect(string executablePath)
        {
            string? directory = Path.GetDirectoryName(executablePath);
            if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, "UnityPlayer.dll"))) return null;
            return File.Exists(Path.Combine(directory, "GameAssembly.dll")) ? "Unity IL2CPP" : "Unity";
        }
    }

    private sealed class UnrealEngineProbe : IEngineProbe
    {
        public string? Detect(string executablePath)
        {
            string fileName = Path.GetFileNameWithoutExtension(executablePath);
            if (fileName.Contains("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
                fileName.Contains("-Win32-Shipping", StringComparison.OrdinalIgnoreCase))
            {
                return "Unreal Engine";
            }

            DirectoryInfo? directory = new DirectoryInfo(Path.GetDirectoryName(executablePath) ?? string.Empty);
            for (int depth = 0; depth < 5 && directory is not null; depth++, directory = directory.Parent)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Engine", "Binaries"))) return "Unreal Engine";
            }
            return null;
        }
    }

    private sealed class GodotEngineProbe : IEngineProbe
    {
        public string? Detect(string executablePath)
        {
            string? directory = Path.GetDirectoryName(executablePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;
            if (Directory.EnumerateFiles(directory, "*.pck").Any() ||
                Directory.Exists(Path.Combine(directory, ".godot")))
            {
                return "Godot";
            }

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executablePath);
            if (new[] { info.ProductName, info.FileDescription, info.CompanyName }.Any(value =>
                    value?.Contains("Godot", StringComparison.OrdinalIgnoreCase) == true))
            {
                return "Godot";
            }

            using FileStream stream = new(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (ContainsGodotMarker(stream, 0)) return "Godot";
            const int rangeSize = 4 * 1024 * 1024;
            return stream.Length > rangeSize && ContainsGodotMarker(stream, stream.Length - rangeSize) ? "Godot" : null;
        }

        private static bool ContainsGodotMarker(Stream stream, long offset)
        {
            const int rangeSize = 4 * 1024 * 1024;
            byte[] buffer = new byte[rangeSize];
            stream.Position = offset;
            int total = 0;
            while (total < buffer.Length)
            {
                int read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0) break;
                total += read;
            }
            return Encoding.ASCII.GetString(buffer, 0, total).Contains("Godot Engine", StringComparison.OrdinalIgnoreCase);
        }
    }
}
