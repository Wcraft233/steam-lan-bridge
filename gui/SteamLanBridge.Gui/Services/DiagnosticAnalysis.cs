using System.Text;
using System.Text.RegularExpressions;

namespace SteamLanBridge.Gui;

// Work only on the filtered call log. A loaded module, a lobby, or a socket count
// cannot identify which API carries gameplay data.
internal sealed class DiagnosticAnalysis
{
    private sealed record Method(string Family, string Transport, bool Send);
    private sealed record Hit(string Name, Method? Method, int FirstLine, int Count);
    private static readonly Dictionary<string, Method> Methods = BuildMethods();
    private readonly Dictionary<string, Hit> _hits = new(StringComparer.Ordinal);
    private readonly HashSet<string> _modules = new(StringComparer.Ordinal);
    private bool _pun;

    private static Dictionary<string, Method> BuildMethods()
    {
        var methods = new Dictionary<string, Method>(StringComparer.Ordinal);
        void Add(string family, string transport, string type, string[] send, string[] receive)
        {
            foreach (string name in send) methods.Add(type + name, new(family, transport, true));
            foreach (string name in receive) methods.Add(type + name, new(family, transport, false));
        }
        Add("Steam P2P", "Steam", "Steamworks.SteamNetworking.", ["SendP2PPacket"], ["ReadP2PPacket"]);
        Add("Steam P2P", "Steam", "Steamworks.NativeMethods.ISteamNetworking_", ["SendP2PPacket"], ["ReadP2PPacket"]);
        foreach (string type in new[] { "Steamworks.SteamNetworkingSockets.", "Steamworks.NativeMethods.ISteamNetworkingSockets_" })
            Add("Steam Networking Sockets", "Steam", type, ["SendMessageToConnection", "SendMessages"],
                ["ReceiveMessagesOnConnection", "ReceiveMessagesOnPollGroup"]);
        Add("EOS P2P", "EOS", "Epic.OnlineServices.P2P.P2PInterface.", ["SendPacket"], ["ReceivePacket"]);
        Add("EOS P2P", "EOS", "Epic.OnlineServices.Bindings.EOS_P2P_", ["SendPacket"], ["ReceivePacket"]);
        Add("Photon", "PhotonPUN", "Photon.Realtime.LoadBalancingClient.", ["OpRaiseEvent"], ["EventReceived", "OnEvent"]);
        Add("Photon", "PhotonPUN", "Photon.Pun.PhotonNetwork.", ["RaiseEvent", "RaiseEventInternal"], ["OnEvent"]);
        return methods;
    }

    public DiagnosticAnalysis(IReadOnlyList<string> calls)
    {
        for (int index = 0; index < calls.Count; index++) {
            string[] chain = calls[index].Split(" > ", StringSplitOptions.None);
            if (chain.Length < 2) continue;
            if (chain[0].EndsWith("BridgeRuntime.StatusLoop", StringComparison.Ordinal)) {
                foreach (string module in new[] { "Steam", "EOS" })
                    if (chain[^1].Contains(module + "=1", StringComparison.Ordinal)) _modules.Add(module);
                continue;
            }
            bool observer = chain[0].Split(' ')[^1] is "PUN" or "PEAK";
            _pun |= observer;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string frame in chain.Skip(1)) {
                string name = frame;
                if (observer && frame.StartsWith("EventReceived.", StringComparison.Ordinal) &&
                    byte.TryParse(frame.AsSpan("EventReceived.".Length), out _))
                    name = "Photon.Realtime.LoadBalancingClient.EventReceived";
                else if (!Regex.IsMatch(frame, @"^(?:Steamworks|Epic\.OnlineServices|Photon|ExitGames|UnityEngine\.Networking|Unity\.Netcode|Mirror|FishNet)\.")) continue;
                _pun |= name.StartsWith("Photon.Pun.", StringComparison.Ordinal);
                if (!seen.Add(name)) continue;
                if (_hits.TryGetValue(name, out var hit)) _hits[name] = hit with { Count = hit.Count + 1 };
                else _hits.Add(name, new(name, Methods.GetValueOrDefault(name), index + 1, 1));
            }
        }
    }

    private bool Supported(Hit hit) => hit.Method != null && (hit.Method.Transport != "PhotonPUN" || _pun);
    private IEnumerable<Hit> Ranked => _hits.Values.OrderByDescending(h => h.Count).ThenBy(h => h.Name, StringComparer.Ordinal);

    public Dictionary<string, string[]> Candidates() => Ranked
        .Where(Supported)
        .GroupBy(h => h.Method!.Transport).ToDictionary(g => g.Key, g => g.Select(h => h.Name).ToArray());

    public string Report(Dictionary<string, string>? files = null)
    {
        var report = new StringBuilder();
        report.AppendLine(I18n.Get("AnalysisTitle"));
        report.AppendLine(I18n.Get(files == null ? "AnalysisExport" : "AnalysisScope"));
        if (_modules.Count > 0)
            report.AppendLine(I18n.Format("AnalysisModules", string.Join(", ", _modules.Order())));

        var ranked = Ranked.ToArray();
        var data = ranked.Where(h => h.Method != null).ToArray();
        void WriteHit(Hit hit) => report.AppendLine("  " + I18n.Format("AnalysisHit", hit.Name, hit.Count, hit.FirstLine));
        foreach (var group in data.GroupBy(h => h.Method!.Family)) {
            bool send = group.Any(h => h.Method!.Send), receive = group.Any(h => !h.Method!.Send);
            string label = group.Key == "Photon" ? (_pun ? "Photon PUN" : "Photon Realtime") : group.Key;
            report.AppendLine().AppendLine($"{label} · " + I18n.Get(send && receive ? "AnalysisBoth" : "AnalysisPartial"));
            foreach (var hit in group) {
                report.Append(I18n.Get(hit.Method!.Send ? "AnalysisSend" : "AnalysisReceive"));
                WriteHit(hit);
            }
            if (group.Key == "Photon" && !_pun) report.AppendLine(I18n.Get("AnalysisRealtime"));
        }
        if (!data.Any(Supported))
            report.AppendLine().AppendLine(I18n.Get("AnalysisInsufficient"));
        else if (files != null) {
            report.AppendLine();
            int expected = data.Where(Supported).Select(h => h.Method!.Transport).Distinct().Count();
            if (expected > 1) report.AppendLine(I18n.Get("AnalysisMultiple"));
            foreach (var (transport, file) in files)
                report.AppendLine(I18n.Format("AnalysisCandidate", transport, file));
            if (files.Count < expected) report.AppendLine(I18n.Get("AnalysisSaveFailed"));
            if (files.Count > 0) report.AppendLine(I18n.Get("AnalysisTrial"));
        }
        var other = ranked.Where(h => h.Method == null).Take(12).ToArray();
        if (other.Length > 0) {
            report.AppendLine().AppendLine(I18n.Get("AnalysisOther"));
            foreach (var hit in other) WriteHit(hit);
        }
        return report.ToString();
    }
}
