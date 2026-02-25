using System.Text.Json.Serialization;
using System.Windows;

namespace SaveGameSync;

public class GameConfig
{
    public string GameName        { get; set; } = string.Empty;
    public string LocalSavePath   { get; set; } = string.Empty;
    public string DriveFolderName { get; set; } = string.Empty;
    public string ExecutablePath  { get; set; } = string.Empty;

    // ── PC-spezifische Validierung – werden NICHT in die JSON gespeichert ────

    [JsonIgnore]
    public bool IsValidOnThisMachine =>
        System.IO.File.Exists(ExecutablePath) &&
        (System.IO.Directory.Exists(LocalSavePath) || System.IO.File.Exists(LocalSavePath));

    [JsonIgnore]
    public bool IsPlayable => IsValidOnThisMachine;

    [JsonIgnore]
    public Visibility WarningVisibility =>
        IsValidOnThisMachine ? Visibility.Collapsed : Visibility.Visible;

    // Used as ListBox display text.
    public override string ToString() => GameName;
}
