using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace SaveGameSync;

public partial class GameDialogWindow : Window
{
    public GameConfig? Result { get; private set; }

    public GameDialogWindow(GameConfig? existing = null)
    {
        InitializeComponent();

        if (existing is not null)
        {
            Title = "Spiel bearbeiten";
            TitleText.Text = "Spiel bearbeiten";
            TxtGameName.Text = existing.GameName;
            TxtDriveFolderName.Text = existing.DriveFolderName;
            TxtExecutablePath.Text = existing.ExecutablePath;
            TxtLocalSavePath.Text = existing.LocalSavePath;
        }
    }

    // ── Title bar drag ──────────────────────────────────────────────────────
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        DragMove();
    }

    // ── Browse buttons ──────────────────────────────────────────────────────
    private void BtnBrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Executable auswählen",
            Filter = "Programme (*.exe)|*.exe|Alle Dateien (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
            TxtExecutablePath.Text = dlg.FileName;
    }

    private void BtnBrowseSaveFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Savegame-Datei auswählen",
            Filter = "Alle Dateien (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
            TxtLocalSavePath.Text = dlg.FileName;
    }

    private void BtnBrowseSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Savegame-Ordner auswählen"
        };

        if (dlg.ShowDialog(this) == true)
            TxtLocalSavePath.Text = dlg.FolderName;
    }

    // ── Action buttons ──────────────────────────────────────────────────────
    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtGameName.Text))
        {
            MessageBox.Show("Bitte einen Spielnamen eingeben.", "Eingabe fehlt",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtGameName.Focus();
            return;
        }

        Result = new GameConfig
        {
            GameName = TxtGameName.Text.Trim(),
            DriveFolderName = TxtDriveFolderName.Text.Trim(),
            ExecutablePath = TxtExecutablePath.Text.Trim(),
            LocalSavePath = TxtLocalSavePath.Text.Trim()
        };

        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
