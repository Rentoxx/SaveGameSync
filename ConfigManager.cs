using System.Text.Json;

namespace SaveGameSync;

public class ConfigManager
{
    private const string ConfigFileName = "games.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public async Task<List<GameConfig>> LoadConfigAsync()
    {
        if (!File.Exists(ConfigFileName))
        {
            var defaultConfig = new List<GameConfig>
            {
                new()
                {
                    GameName = "The Binding of Isaac",
                    LocalSavePath = "TestSaveDir",
                    DriveFolderName = "Isaac_Saves",
                    ExecutablePath = @"C:\Windows\notepad.exe"
                }
            };

            await SaveConfigAsync(defaultConfig);
            Console.WriteLine($"'{ConfigFileName}' nicht gefunden – Datei mit Dummy-Eintrag erstellt.");
            return defaultConfig;
        }

        var json = await File.ReadAllTextAsync(ConfigFileName);
        return JsonSerializer.Deserialize<List<GameConfig>>(json, JsonOptions) ?? [];
    }

    public async Task SaveConfigAsync(List<GameConfig> games)
    {
        var json = JsonSerializer.Serialize(games, JsonOptions);
        await File.WriteAllTextAsync(ConfigFileName, json);
    }
}
