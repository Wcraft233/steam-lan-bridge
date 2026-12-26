using System.Text.Json.Serialization;

namespace SteamLanBridge.Gui;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameSource
{
    Steam,
    Manual,
    Epic,
    Uplay,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameBitness
{
    Unknown,
    X86,
    X64,
    Arm64,
}

public sealed class GameEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public GameSource Source { get; set; }
    public string? SteamAppId { get; set; }
    public string ExecutablePath { get; set; } = string.Empty;
    public GameBitness Bitness { get; set; }
    public string EngineName { get; set; } = "未识别";

    public string? InstallDir { get; set; }
    public DateTimeOffset? InstalledAtUtc { get; set; }
    public string? InstallArch { get; set; }
    public string? InstalledVersion { get; set; }
    public string LoaderName { get; set; } = string.Empty;
    // Keep the JSON keys used by v0.24.0 so existing per-game choices round-trip.
    [JsonPropertyName("PeakDirect")]
    public bool PhotonDirect { get; set; }
    [JsonPropertyName("PeakAddress")]
    public string PhotonAddress { get; set; } = "";
    public int PhotonPairEvent { get; set; } = 191;
    [JsonPropertyName("PeakPort")]
    public int PhotonPort { get; set; } = 30001;

    [JsonIgnore]
    public bool IsInstalled => !string.IsNullOrWhiteSpace(InstallDir);

    [JsonIgnore]
    public bool IsAvailable => !string.IsNullOrWhiteSpace(ExecutablePath) && File.Exists(ExecutablePath);

    [JsonIgnore]
    public bool SupportedArchitecture => Bitness is GameBitness.X64 or GameBitness.X86;

    [JsonIgnore]
    public bool CanInstall => IsAvailable && SupportedArchitecture;

    [JsonIgnore]
    public string BitnessLabel => Bitness switch
    {
        GameBitness.X86 => "Win32",
        GameBitness.X64 => "x64",
        GameBitness.Arm64 => "ARM64",
        _ => I18n.Get("Unknown"),
    };

    [JsonIgnore]
    public string EngineLabel => string.IsNullOrWhiteSpace(EngineName) || EngineName == "未识别"
        ? I18n.Get("UnknownEngine") : EngineName;

    [JsonIgnore]
    public string ConfigPath => IsInstalled
        ? Path.Combine(Path.GetDirectoryName(InstallDir!) ?? string.Empty, "runtime", ModInstaller.RuntimeConfigFileNameFor(Id))
        : string.Empty;

    [JsonIgnore]
    public string LaunchConfigPath => IsInstalled ? ConfigPath + ".slb-launch" : string.Empty;

    [JsonIgnore]
    public string LauncherPath => IsInstalled ? Path.Combine(InstallDir!, ModInstaller.LauncherFileName) : string.Empty;
}

public sealed class GuiState
{
    public List<GameEntry> Games { get; set; } = new();
}
