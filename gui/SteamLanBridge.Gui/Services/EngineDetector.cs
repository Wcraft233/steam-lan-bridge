using System.Buffers;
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
        : this(new IEngineProbe[]
        {
            new UnityEngineProbe(),
            new UnrealEngineProbe(),
            new GodotEngineProbe(),
            new ElectronEngineProbe(),
            new JavaEngineProbe(),
        })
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
            const int rangeSize = 4 * 1024 * 1024;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            try
            {
                long length = stream.Length;
                if (length <= 2 * rangeSize) return ContainsGodotMarker(stream, (int)length, buffer) ? "Godot" : null;
                if (ContainsGodotMarker(stream, rangeSize, buffer)) return "Godot";
                stream.Position = length - rangeSize;
                return ContainsGodotMarker(stream, rangeSize, buffer) ? "Godot" : null;
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }

        private static bool ContainsGodotMarker(Stream stream, int remaining, Span<byte> buffer)
        {
            ReadOnlySpan<byte> marker = "Godot Engine"u8;
            int carry = 0;
            while (remaining > 0)
            {
                int read = stream.Read(buffer.Slice(carry, Math.Min(remaining, buffer.Length - carry)));
                if (read == 0) break;
                remaining -= read;
                var data = buffer[..(carry + read)];
                int offset = 0;
                while (data.Length - offset >= marker.Length)
                {
                    int found = data[offset..].IndexOfAny((byte)'G', (byte)'g');
                    if (found < 0) break;
                    offset += found;
                    if (data.Length - offset < marker.Length) break;
                    if (Ascii.EqualsIgnoreCase(data.Slice(offset, marker.Length), marker)) return true;
                    ++offset;
                }
                // Keep a possible marker prefix split across two reads.
                carry = Math.Min(marker.Length - 1, data.Length);
                data[^carry..].CopyTo(buffer);
            }
            return false;
        }
    }

    private sealed class ElectronEngineProbe : IEngineProbe
    {
        public string? Detect(string executablePath)
        {
            string? directory = Path.GetDirectoryName(executablePath);
            for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(directory); depth++, directory = Path.GetDirectoryName(directory))
            {
                string resources = Path.Combine(directory, "resources");
                if (File.Exists(Path.Combine(resources, "app.asar")) ||
                    Directory.Exists(Path.Combine(resources, "app")))
                {
                    return "Electron";
                }
                if (File.Exists(Path.Combine(directory, "icudtl.dat")) &&
                    (File.Exists(Path.Combine(directory, "resources.pak")) ||
                     File.Exists(Path.Combine(directory, "v8_context_snapshot.bin"))) &&
                    (File.Exists(Path.Combine(directory, "libGLESv2.dll")) ||
                     File.Exists(Path.Combine(directory, "ffmpeg.dll")) ||
                     File.Exists(Path.Combine(directory, "d3dcompiler_47.dll"))))
                {
                    return "Electron";
                }
            }

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executablePath);
            if (new[] { info.ProductName, info.FileDescription, info.CompanyName }.Any(value =>
                    value?.Contains("Electron", StringComparison.OrdinalIgnoreCase) == true))
            {
                return "Electron";
            }
            return null;
        }
    }

    private sealed class JavaEngineProbe : IEngineProbe
    {
        public string? Detect(string executablePath)
        {
            string fileName = Path.GetFileNameWithoutExtension(executablePath);
            if (fileName.Equals("java", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("javaw", StringComparison.OrdinalIgnoreCase))
            {
                return "Java";
            }

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executablePath);
            if (new[] { info.ProductName, info.FileDescription, info.CompanyName }.Any(value =>
                    value?.Contains("Java", StringComparison.OrdinalIgnoreCase) == true ||
                    value?.Contains("OpenJDK", StringComparison.OrdinalIgnoreCase) == true ||
                    value?.Contains("Adoptium", StringComparison.OrdinalIgnoreCase) == true ||
                    value?.Contains("Temurin", StringComparison.OrdinalIgnoreCase) == true))
            {
                return "Java";
            }

            string? directory = Path.GetDirectoryName(executablePath);
            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(directory); depth++, directory = Path.GetDirectoryName(directory))
            {
                if (Directory.EnumerateFiles(directory, "*.jar", SearchOption.TopDirectoryOnly).Any()) return "Java";
                foreach (string runtime in new[] { "jre", "jdk", "runtime" })
                {
                    string bin = Path.Combine(directory, runtime, "bin");
                    if (File.Exists(Path.Combine(bin, "java.exe")) || File.Exists(Path.Combine(bin, "javaw.exe")))
                    {
                        return "Java";
                    }
                }
            }
            return null;
        }
    }
}
