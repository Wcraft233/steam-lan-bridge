using System.Text.Json;
using System.Text.Json.Serialization;

namespace SteamLanBridge.Gui;

public sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;

    public StateStore(string? path = null)
    {
        _path = path ?? AppPaths.StateFile;
    }

    public string FilePath => _path;

    public GuiState Load(out string? error)
    {
        error = null;
        if (!File.Exists(_path)) return new GuiState();

        try
        {
            using FileStream stream = File.OpenRead(_path);
            GuiState? state = JsonSerializer.Deserialize<GuiState>(stream, JsonOptions);
            if (state is null) return new GuiState();
            state.Games ??= new List<GameEntry>();
            return state;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new GuiState();
        }
    }

    public void Save(GuiState state)
    {
        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        string temporary = _path + ".tmp";
        using (FileStream stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, state, JsonOptions);
        }
        File.Move(temporary, _path, true);
    }
}

