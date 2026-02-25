using System.Text.Json;

namespace SaveGameSync;

public class ConfigManager
{
    public const string ConfigFileName = "games.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public async Task<List<GameConfig>> LoadConfigAsync()
    {
        if (!File.Exists(ConfigFileName))
            return [];

        var json = await File.ReadAllTextAsync(ConfigFileName);
        return JsonSerializer.Deserialize<List<GameConfig>>(json, JsonOptions) ?? [];
    }

    public async Task SaveConfigAsync(List<GameConfig> games)
    {
        var json = JsonSerializer.Serialize(games, JsonOptions);
        await File.WriteAllTextAsync(ConfigFileName, json);
    }
}
