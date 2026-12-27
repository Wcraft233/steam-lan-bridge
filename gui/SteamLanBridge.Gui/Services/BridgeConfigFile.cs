using System.Globalization;
using System.Text;

namespace SteamLanBridge.Gui;

public sealed class BridgeSettings
{
    public string Role { get; set; } = "host";
    public string LogLevel { get; set; } = "info";
    public string LogFile { get; set; } = string.Empty;
    public string StatusFile { get; set; } = string.Empty;
    public string ListenHost { get; set; } = "0.0.0.0";
    public int ListenPort { get; set; } = 30001;
    public bool DetectEnabled { get; set; } = true;
    public int DetectIntervalMs { get; set; } = 1000;
    public int DetectMinPort { get; set; } = 1024;
    public int DetectMaxPort { get; set; } = 65535;
    public string ExcludePorts { get; set; } = string.Empty;
    public bool DiagnosticMode { get; set; }
    public bool SkipCompatibility { get; set; }
    public RoleTriggers? RoleTriggers { get; set; }
    public bool PhotonDirect { get; set; }
    public string PhotonAddress { get; set; } = "";
    public int PhotonPairEvent { get; set; } = 191;
    public int PhotonPort { get; set; } = 30001;
    public bool SteamEnabled { get; set; } = true;
    public bool SteamPromptOnJoin { get; set; } = true;
    public string LastJoinHost { get; set; } = string.Empty;
    public int LastJoinPort { get; set; }
    public string UiMode { get; set; } = "popup";

    public static BridgeSettings CreateDefault() => new();
}

public static class BridgeConfigFile
{
    public static BridgeSettings Load(string path)
    {
        if (!File.Exists(path)) return BridgeSettings.CreateDefault();
        Dictionary<string, string> values = Parse(path);
        string role = Get(values, "bridge.role", "host").ToLowerInvariant();
        if (role != "join") role = "host";

        BridgeSettings settings = new() { Role = role, LogLevel = Get(values, "bridge.log_level", "info") };
        settings.LogFile = Get(values, "bridge.log_file", string.Empty);
        settings.StatusFile = Get(values, "bridge.status_file", string.Empty);
        settings.ListenHost = Get(values, "tcp.listen_host", "0.0.0.0");
        settings.ListenPort = ParseInt(Get(values, "tcp.listen_port", "30001"), 30001, 1, 65535);
        settings.DetectEnabled = ParseBool(Get(values, "detect.enabled", "true"), true);
        settings.DetectIntervalMs = ParseInt(Get(values, "detect.interval_ms", "1000"), 1000, 100, 60000);
        settings.DetectMinPort = ParseInt(Get(values, "detect.min_port", "1024"), 1024, 1, 65535);
        settings.DetectMaxPort = ParseInt(Get(values, "detect.max_port", "65535"), 65535, 1, 65535);
        settings.ExcludePorts = Get(values, "detect.exclude_ports", string.Empty);
        settings.SkipCompatibility = ParseBool(Get(values, "compatibility.skip", "false"), false);
        if (!settings.SkipCompatibility && values.ContainsKey("compatibility.join_on")) {
            string[] Events(string key) => Get(values, "compatibility." + key, "")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var rules = new RoleTriggers(Events("host_on"), Events("join_on"), Events("reset_on"));
            if (!rules.IsValid()) throw new InvalidDataException(I18n.Get("BadManifest"));
            settings.RoleTriggers = rules;
        }
        settings.DiagnosticMode = ParseBool(Get(values, "diagnostics.enabled", "false"), false);
        string PhotonSetting(string key, string fallback) => Get(values, "photon." + key, Get(values, "peak." + key, fallback));
        settings.PhotonDirect = ParseBool(PhotonSetting("direct", "false"), false);
        settings.PhotonAddress = PhotonSetting("address", "");
        settings.PhotonPort = ParseInt(PhotonSetting("port", "30001"), 30001, 1, 65535);
        settings.PhotonPairEvent = ParseInt(PhotonSetting("pair_event", "191"), 191, 1, 199);
        settings.SteamEnabled = ParseBool(Get(values, "steam.enabled", "true"), true);
        settings.SteamPromptOnJoin = ParseBool(Get(values, "steam.prompt_on_join", "true"), true);
        settings.LastJoinHost = Get(values, "steam.last_join_host", string.Empty);
        settings.LastJoinPort = ParseInt(Get(values, "steam.last_join_port", "0"), 0, 0, 65535);
        settings.UiMode = string.Equals(Get(values, "ui.mode", "popup"), "overlay", StringComparison.OrdinalIgnoreCase)
            ? "overlay"
            : "popup";
        if (!values.ContainsKey("steam.enabled") && role == "host")
            settings.SteamEnabled = ParseBool(Get(values, "tcp.enabled", "false"), false);
        if (settings.DiagnosticMode) { settings.SteamEnabled = false; settings.DetectEnabled = true; settings.PhotonDirect = false; }
        if (settings.DetectMinPort > settings.DetectMaxPort)
        {
            settings.DetectMinPort = 1024;
            settings.DetectMaxPort = 65535;
        }
        return settings;
    }

    public static List<string> Validate(BridgeSettings settings)
    {
        List<string> errors = new();
        if (settings.Role != "host" && settings.Role != "join") errors.Add(I18n.Get("InvalidRole"));
        if (settings.SteamEnabled && settings.Role == "host")
        {
            if (string.IsNullOrWhiteSpace(settings.ListenHost)) errors.Add(I18n.Format("ListenRequired", "TCP"));
            if (settings.ListenPort is < 1 or > 65535) errors.Add(I18n.Format("ListenRange", "TCP"));
        }
        if (settings.LastJoinPort is < 0 or > 65535 ||
            (settings.SteamEnabled && settings.Role == "join" && !settings.SteamPromptOnJoin &&
             (string.IsNullOrWhiteSpace(settings.LastJoinHost) || settings.LastJoinPort == 0)))
            errors.Add(I18n.Get("InvalidJoin"));
        if (settings.DetectIntervalMs < 100 || settings.DetectIntervalMs > 60000) errors.Add(I18n.Get("InvalidInterval"));
        if (settings.DetectMinPort < 1 || settings.DetectMaxPort > 65535 || settings.DetectMinPort > settings.DetectMaxPort)
        {
            errors.Add(I18n.Get("InvalidPorts"));
        }
        if (!settings.SteamEnabled && !settings.DetectEnabled) errors.Add(I18n.Get("EnableTransport"));
        if (settings.PhotonPairEvent is < 1 or > 199) errors.Add(I18n.Get("PhotonPairEvent"));
        if (settings.PhotonPort is < 1 or > 65535 ||
            (settings.PhotonAddress.Length > 0 && Uri.CheckHostName(settings.PhotonAddress) is not (UriHostNameType.IPv4 or UriHostNameType.Dns)))
            errors.Add(I18n.Get("InvalidJoin"));
        return errors;
    }

    public static void Save(string path, BridgeSettings settings)
    {
        List<string> errors = Validate(settings);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));

        StringBuilder text = new();
        text.AppendLine("# SteamLanBridge (GUI)");
        text.AppendLine("[bridge]");
        text.AppendLine("role=" + settings.Role);
        text.AppendLine("log_level=" + settings.LogLevel);
        if (!string.IsNullOrWhiteSpace(settings.LogFile)) text.AppendLine($"log_file=\"{settings.LogFile}\"");
        if (!string.IsNullOrWhiteSpace(settings.StatusFile)) text.AppendLine($"status_file=\"{settings.StatusFile}\"");
        if ((settings.SteamEnabled || settings.DiagnosticMode) && settings.Role == "host")
        {
            text.AppendLine("[tcp]");
            text.AppendLine("enabled=" + (settings.SteamEnabled && !settings.DiagnosticMode ? "true" : "false"));
            text.AppendLine("listen_host=" + settings.ListenHost.Trim());
            text.AppendLine("listen_port=" + settings.ListenPort.ToString(CultureInfo.InvariantCulture));
        }
        if (settings.SkipCompatibility) {
            text.AppendLine("[compatibility]");
            text.AppendLine("skip=true");
        } else if (!settings.DiagnosticMode && settings.RoleTriggers is { } rules) {
            if (!rules.IsValid()) throw new InvalidDataException(I18n.Get("BadManifest"));
            text.AppendLine("[compatibility]");
            text.AppendLine("host_on=" + string.Join(',', rules.Host));
            text.AppendLine("join_on=" + string.Join(',', rules.Join));
            text.AppendLine("reset_on=" + string.Join(',', rules.Reset));
        }
        text.AppendLine("[diagnostics]");
        text.AppendLine("enabled=" + (settings.DiagnosticMode ? "true" : "false"));
        if (settings.PhotonDirect && !settings.DiagnosticMode)
        {
            text.AppendLine("[photon]");
            text.AppendLine("pair_event=" + settings.PhotonPairEvent.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("direct=true");
            text.AppendLine("address=" + settings.PhotonAddress);
            text.AppendLine("port=" + settings.PhotonPort.ToString(CultureInfo.InvariantCulture));
        }
        text.AppendLine("[steam]");
        text.AppendLine("enabled=" + (settings.SteamEnabled ? "true" : "false"));
        text.AppendLine("prompt_on_join=" + (settings.SteamPromptOnJoin ? "true" : "false"));
        text.AppendLine("last_join_host=" + settings.LastJoinHost);
        text.AppendLine("last_join_port=" + (settings.LastJoinPort > 0 ? settings.LastJoinPort.ToString(CultureInfo.InvariantCulture) : string.Empty));
        text.AppendLine("[ui]");
        text.AppendLine("mode=" + (string.Equals(settings.UiMode, "overlay", StringComparison.OrdinalIgnoreCase) ? "overlay" : "popup"));
        text.AppendLine("[detect]");
        text.AppendLine("enabled=" + (settings.DetectEnabled ? "true" : "false"));
        text.AppendLine("interval_ms=" + settings.DetectIntervalMs.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("min_port=" + settings.DetectMinPort.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("max_port=" + settings.DetectMaxPort.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(settings.ExcludePorts)) text.AppendLine("exclude_ports=" + settings.ExcludePorts);
        Compatibility.SaveFile(path, Encoding.UTF8.GetBytes(text.ToString()));
    }

    private static Dictionary<string, string> Parse(string path)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        string section = string.Empty;
        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            if (line[0] == '[')
            {
                int end = line.IndexOf(']');
                if (end > 1) section = line.Substring(1, end - 1).Trim().ToLowerInvariant();
                continue;
            }
            int equals = line.IndexOf('=');
            if (equals <= 0 || section.Length == 0) continue;
            string key = line.Substring(0, equals).Trim().ToLowerInvariant();
            string value = StripInlineComment(line.Substring(equals + 1).Trim());
            if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value.Substring(1, value.Length - 2);
            }
            values[section + "." + key] = value;
        }
        return values;
    }

    private static string StripInlineComment(string value)
    {
        bool single = false;
        bool quote = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\'' && !quote) single = !single;
            if (c == '"' && !single) quote = !quote;
            if ((c == ';' || c == '#') && !single && !quote && (i == 0 || char.IsWhiteSpace(value[i - 1])))
            {
                return value.Substring(0, i).TrimEnd();
            }
        }
        return value;
    }

    private static string Get(Dictionary<string, string> values, string key, string fallback) =>
        values.TryGetValue(key, out string? value) ? value : fallback;

    private static bool ParseBool(string raw, bool fallback)
    {
        string value = raw.Trim().ToLowerInvariant();
        if (value is "1" or "true" or "yes" or "on") return true;
        if (value is "0" or "false" or "no" or "off") return false;
        return fallback;
    }

    private static int ParseInt(string raw, int fallback, int minimum, int maximum) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= minimum && value <= maximum
            ? value : fallback;
}
