namespace SaveGameSync;

public class GameConfig
{
    public string GameName { get; set; } = string.Empty;
    public string LocalSavePath { get; set; } = string.Empty;
    public string DriveFolderName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;

    // Used as ListBox display text.
    public override string ToString() => GameName;
}
