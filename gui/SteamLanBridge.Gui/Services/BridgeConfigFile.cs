using System.Globalization;
using System.Text;

namespace SteamLanBridge.Gui;

public sealed class EndpointSettings
{
    public bool Enabled { get; set; }
    public string ListenHost { get; set; } = "0.0.0.0";
    public int ListenPort { get; set; } = 30001;
    public string TargetHost { get; set; } = "127.0.0.1";
    public int TargetPort { get; set; } = 27015;
    public int ConnectTimeoutMs { get; set; } = 3000;
    public int IdleTimeoutSec { get; set; } = 120;
}

public sealed class BridgeSettings
{
    public string Role { get; set; } = "host";
    public string LogLevel { get; set; } = "info";
    public string LogFile { get; set; } = string.Empty;
    public string StatusFile { get; set; } = string.Empty;
    public EndpointSettings Tcp { get; set; } = new();
    public EndpointSettings Udp { get; set; } = new() { Enabled = true, ListenPort = 30002 };
    public bool DetectEnabled { get; set; } = true;
    public int DetectIntervalMs { get; set; } = 1000;
    public int DetectMinPort { get; set; } = 1024;
    public int DetectMaxPort { get; set; } = 65535;
    public string ExcludePorts { get; set; } = string.Empty;
    public bool SteamEnabled { get; set; } = true;
    public bool SteamPromptOnJoin { get; set; } = true;
    public string LastJoinHost { get; set; } = string.Empty;
    public int LastJoinPort { get; set; }
    public string UiMode { get; set; } = "popup";

    public static BridgeSettings CreateDefault() => new()
    {
        Role = "host",
        Tcp = new EndpointSettings { Enabled = true, ListenHost = "0.0.0.0", ListenPort = 30001, TargetHost = "127.0.0.1", TargetPort = 27015 },
        Udp = new EndpointSettings { Enabled = true, ListenHost = "0.0.0.0", ListenPort = 30002, TargetHost = "127.0.0.1", TargetPort = 27015 },
        SteamEnabled = true,
        SteamPromptOnJoin = true,
    };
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
        settings.Tcp = ReadEndpoint(values, "tcp", role, 30001);
        settings.Udp = ReadEndpoint(values, "udp", role, 30002);
        settings.DetectEnabled = ParseBool(Get(values, "detect.enabled", "true"), true);
        settings.DetectIntervalMs = ParseInt(Get(values, "detect.interval_ms", "1000"), 1000, 100, 60000);
        settings.DetectMinPort = ParseInt(Get(values, "detect.min_port", "1024"), 1024, 1, 65535);
        settings.DetectMaxPort = ParseInt(Get(values, "detect.max_port", "65535"), 65535, 1, 65535);
        settings.ExcludePorts = Get(values, "detect.exclude_ports", string.Empty);
        settings.SteamEnabled = ParseBool(Get(values, "steam.enabled", "true"), true);
        settings.SteamPromptOnJoin = ParseBool(Get(values, "steam.prompt_on_join", "true"), true);
        settings.LastJoinHost = Get(values, "steam.last_join_host", string.Empty);
        settings.LastJoinPort = ParseInt(Get(values, "steam.last_join_port", "0"), 0, 0, 65535);
        settings.UiMode = string.Equals(Get(values, "ui.mode", "popup"), "overlay", StringComparison.OrdinalIgnoreCase)
            ? "overlay"
            : "popup";
        if (!values.ContainsKey("steam.enabled") && !settings.Tcp.Enabled &&
            !(settings.Role == "join" && settings.SteamPromptOnJoin))
        {
            settings.SteamEnabled = false;
            settings.SteamPromptOnJoin = false;
        }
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
        ValidateEndpoint("TCP", settings.Tcp, settings.Role, errors);
        ValidateEndpoint("UDP", settings.Udp, settings.Role, errors);
        if (settings.DetectIntervalMs < 100 || settings.DetectIntervalMs > 60000) errors.Add(I18n.Get("InvalidInterval"));
        if (settings.DetectMinPort < 1 || settings.DetectMaxPort > 65535 || settings.DetectMinPort > settings.DetectMaxPort)
        {
            errors.Add(I18n.Get("InvalidPorts"));
        }
        bool promptJoin = settings.SteamEnabled && settings.Role == "join" && settings.SteamPromptOnJoin;
        if (!settings.Tcp.Enabled && !settings.Udp.Enabled && !settings.DetectEnabled && !promptJoin)
            errors.Add(I18n.Get("EnableTransport"));
        if (settings.SteamEnabled && !settings.Tcp.Enabled && !promptJoin)
        {
            errors.Add(I18n.Get("RequireTcp"));
        }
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
        AppendEndpoint(text, "tcp", settings.Tcp, includeIdle: true);
        AppendEndpoint(text, "udp", settings.Udp, includeIdle: true);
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
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
    }

    private static EndpointSettings ReadEndpoint(Dictionary<string, string> values, string prefix, string role, int defaultListenPort)
    {
        string defaultListenHost = role == "host" ? "0.0.0.0" : "127.0.0.1";
        string defaultTargetHost = role == "host" ? "127.0.0.1" : string.Empty;
        string targetPortText = Get(values, prefix + ".target_port", "27015");
        int targetPort = string.IsNullOrWhiteSpace(targetPortText)
            ? 0
            : ParseInt(targetPortText, 27015, 0, 65535);
        return new EndpointSettings
        {
            Enabled = ParseBool(Get(values, prefix + ".enabled", "false"), false),
            ListenHost = Get(values, prefix + ".listen_host", defaultListenHost),
            ListenPort = ParseInt(Get(values, prefix + ".listen_port", defaultListenPort.ToString(CultureInfo.InvariantCulture)), defaultListenPort, 1, 65535),
            TargetHost = Get(values, prefix + ".target_host", defaultTargetHost),
            TargetPort = targetPort,
            ConnectTimeoutMs = ParseInt(Get(values, prefix + ".connect_timeout_ms", "3000"), 3000, 100, 60000),
            IdleTimeoutSec = ParseInt(Get(values, prefix + ".idle_timeout_sec", "120"), 120, 1, 86400),
        };
    }

    private static void ValidateEndpoint(string name, EndpointSettings endpoint, string role, List<string> errors)
    {
        if (!endpoint.Enabled) return;
        if (string.IsNullOrWhiteSpace(endpoint.ListenHost)) errors.Add(I18n.Format("ListenRequired", name));
        if (endpoint.ListenPort < 1 || endpoint.ListenPort > 65535) errors.Add(I18n.Format("ListenRange", name));
        if (string.IsNullOrWhiteSpace(endpoint.TargetHost))
        {
            errors.Add(role == "join" ? I18n.Format("PeerRequired", name) : I18n.Format("TargetRequired", name));
        }
        if (endpoint.TargetPort < 1 || endpoint.TargetPort > 65535) errors.Add(I18n.Format("TargetRange", name));
        if (endpoint.ConnectTimeoutMs < 100 || endpoint.ConnectTimeoutMs > 60000) errors.Add(I18n.Format("ConnectRange", name));
        if (endpoint.IdleTimeoutSec < 1 || endpoint.IdleTimeoutSec > 86400) errors.Add(I18n.Format("IdleRange", name));
    }

    private static void AppendEndpoint(StringBuilder text, string name, EndpointSettings endpoint, bool includeIdle)
    {
        text.AppendLine("[" + name + "]");
        text.AppendLine("enabled=" + (endpoint.Enabled ? "true" : "false"));
        text.AppendLine("listen_host=" + endpoint.ListenHost.Trim());
        text.AppendLine("listen_port=" + endpoint.ListenPort.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("target_host=" + endpoint.TargetHost.Trim());
        text.AppendLine("target_port=" + (endpoint.TargetPort > 0 ? endpoint.TargetPort.ToString(CultureInfo.InvariantCulture) : string.Empty));
        text.AppendLine("connect_timeout_ms=" + endpoint.ConnectTimeoutMs.ToString(CultureInfo.InvariantCulture));
        if (includeIdle) text.AppendLine("idle_timeout_sec=" + endpoint.IdleTimeoutSec.ToString(CultureInfo.InvariantCulture));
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
