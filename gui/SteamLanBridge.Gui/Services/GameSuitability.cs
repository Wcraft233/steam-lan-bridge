using System.Text.Json.Serialization;

namespace SteamLanBridge.Gui;

public sealed record GameSuitability(string Status, string? Text = null, string? Reason = null, string? ReasonKey = null)
{
    [JsonIgnore] public bool Incompatible => Status == "incompatible";

    [JsonIgnore] public string Label => Status switch {
        "worksWell" => I18n.Get("WorksWell"),
        "limited" => I18n.Get("LimitedSupport"),
        "experimental" => I18n.Get("Experimental"),
        "incompatible" => I18n.Get("Incompatible"),
        "custom" => Text ?? "",
        _ => I18n.Get("Untested")
    };

    [JsonIgnore] public string? Explanation => ReasonKey switch {
        "ownServers" => I18n.Get("UsesOwnServers"),
        "unsupportedProtocol" => I18n.Get("UnsupportedProtocol"),
        _ => Reason
    };

    internal bool IsValid()
    {
        static bool Valid(string? text, int max) => !string.IsNullOrWhiteSpace(text) &&
            text.Length <= max && !text.Any(char.IsControl);
        if (ReasonKey is not (null or "ownServers" or "unsupportedProtocol")) return false;
        if (Reason != null && (ReasonKey != null || !Valid(Reason, 500))) return false;
        if (Status == "custom") return Valid(Text, 80);
        if (Text != null) return false;
        return Status is "worksWell" or "limited" or "experimental" or "untested" ||
            (Incompatible && (Reason != null || ReasonKey != null));
    }
}
