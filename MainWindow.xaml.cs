using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Google.Apis.Drive.v3;

namespace SaveGameSync;

public partial class MainWindow : Window
{
    // ── DWM dark title bar ──────────────────────────────────────────────────
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr,
        ref int attrValue, int attrSize);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        int value  = 1;
        DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref value, Marshal.SizeOf(value));
    }

    // ── Backend state ───────────────────────────────────────────────────────
    private DriveService?          _driveService;
    private GoogleDriveSyncEngine? _syncEngine;
    private readonly ConfigManager _configManager = new();
    private List<GameConfig>       _games         = [];
    private bool                   _isRunning;

    public MainWindow()
    {
        InitializeComponent();
    }

    // ── Form load: local config → auth → cloud config sync ──────────────────

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // Show local config instantly so the UI isn't blank during auth
        _games = await _configManager.LoadConfigAsync();
        RefreshGameList();

        Log("Verbinde mit Google Drive...");
        try
        {
            _driveService = await new GoogleDriveAuthManager().GetDriveServiceAsync();
            _syncEngine   = new GoogleDriveSyncEngine(_driveService);
            Log("Google Drive verbunden.");
            SetStatus(connected: true);

            // Sync games.json from cloud before using it
            Log("Synchronisiere Konfiguration...");
            bool downloaded = await _syncEngine.DownloadAppConfigAsync(
                ConfigManager.ConfigFileName);

            if (downloaded)
            {
                Log("Neuere Konfiguration aus der Cloud geladen.");
                _games = await _configManager.LoadConfigAsync();
                RefreshGameList();
            }
            else
            {
                Log("Konfiguration ist aktuell. Bereit.");
            }
        }
        catch (Exception ex)
        {
            Log($"[FEHLER] Authentifizierung: {ex.Message}");
            SetStatus(connected: false, error: true);
            MessageBox.Show(
                $"Google Drive Authentifizierung fehlgeschlagen:\n\n{ex.Message}",
                "Verbindungsfehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── Game list management ────────────────────────────────────────────────

    private void RefreshGameList()
    {
        var selected = GameListBox.SelectedItem as GameConfig;
        GameListBox.ItemsSource = null;
        GameListBox.ItemsSource = _games;

        if (selected is not null)
        {
            var idx = _games.IndexOf(selected);
            if (idx >= 0) GameListBox.SelectedIndex = idx;
        }
    }

    private void GameListBox_SelectionChanged(object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ShowSelectedGame();
    }

    private void ShowSelectedGame()
    {
        if (GameListBox.SelectedItem is GameConfig game)
        {
            // Set DataContext so {Binding WarningVisibility} and {Binding IsPlayable} work
            GameCard.DataContext = game;

            CardGameName.Text    = game.GameName;
            CardDriveFolder.Text = string.IsNullOrEmpty(game.DriveFolderName)
                ? "(nicht gesetzt)"
                : $"SaveGameSync/{game.DriveFolderName}";
            CardExePath.Text     = string.IsNullOrEmpty(game.ExecutablePath)
                ? "(nicht gesetzt)"
                : game.ExecutablePath;
            CardSavePath.Text    = string.IsNullOrEmpty(game.LocalSavePath)
                ? "(nicht gesetzt)"
                : game.LocalSavePath;

            GameCard.Visibility        = Visibility.Visible;
            PlaceholderText.Visibility = Visibility.Collapsed;
        }
        else
        {
            GameCard.DataContext        = null;
            GameCard.Visibility        = Visibility.Collapsed;
            PlaceholderText.Visibility = Visibility.Visible;
        }
    }

    // ── Add game ────────────────────────────────────────────────────────────

    private async void BtnNewGame_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new GameDialogWindow { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null) return;

        _games.Add(dlg.Result);
        await SaveAndSyncConfigAsync();
        RefreshGameList();
        GameListBox.SelectedItem = dlg.Result;
        Log($"Spiel '{dlg.Result.GameName}' hinzugefügt.");
    }

    // ── Edit game ───────────────────────────────────────────────────────────

    private async void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        if (GameListBox.SelectedItem is not GameConfig game) return;

        var dlg = new GameDialogWindow(game) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null) return;

        var idx = _games.IndexOf(game);
        if (idx >= 0) _games[idx] = dlg.Result;

        await SaveAndSyncConfigAsync();

        // Refresh list + re-select → ShowSelectedGame() re-evaluates IsValidOnThisMachine
        RefreshGameList();
        GameListBox.SelectedIndex = idx;
        Log($"Spiel '{dlg.Result.GameName}' aktualisiert.");
    }

    // ── Remove game ─────────────────────────────────────────────────────────

    private async void BtnRemove_Click(object sender, RoutedEventArgs e)
    {
        if (GameListBox.SelectedItem is not GameConfig game) return;

        var answer = MessageBox.Show(
            $"'{game.GameName}' aus der Liste entfernen?",
            "Bestätigen", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        _games.Remove(game);
        await SaveAndSyncConfigAsync();
        RefreshGameList();
        Log($"Spiel '{game.GameName}' entfernt.");
    }

    // ── Play pipeline ───────────────────────────────────────────────────────

    private async void BtnPlay_Click(object sender, RoutedEventArgs e)
    {
        // Guard: IsEnabled binding handles invalid paths; this guards re-entry
        if (_isRunning) return;

        if (_syncEngine is null)
        {
            MessageBox.Show("Authentifizierung noch nicht abgeschlossen. Bitte warten.",
                "Nicht bereit", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (GameListBox.SelectedItem is not GameConfig game) return;

        SetActionsEnabled(false);

        try
        {
            Log($"━━━ {game.GameName} ━━━");

            Log("Bereite Drive-Ordner vor...");
            var folderId = await _syncEngine.GetOrCreateGameFolderAsync(game.DriveFolderName);
            Log($"  Ordner: SaveGameSync/{game.DriveFolderName}");

            Log("Prüfe Cloud-Saves...");
            var dlStatus = await _syncEngine.DownloadLatestSavegameAsync(game.LocalSavePath, folderId);
            Log($"  {dlStatus}");

            Log($"Starte '{game.GameName}'...");
            await new GameProcessMonitor().RunGameAndWaitAsync(game.ExecutablePath);
            Log("Spiel beendet.");

            Log("Lade Saves in die Cloud hoch...");
            var uploadStatus = await _syncEngine.UploadOrUpdateSavegameAsync(game.LocalSavePath, folderId);
            Log($"  {uploadStatus}");
            Log("Synchronisation abgeschlossen.");
        }
        catch (ArgumentException ex)
        {
            Log($"[FEHLER] Konfiguration: {ex.Message}");
            MessageBox.Show(ex.Message, "Konfigurationsfehler",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log($"[FEHLER] {ex.Message}");
            MessageBox.Show(ex.Message, "Fehler",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetActionsEnabled(true);
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Persists the game list locally and syncs it to Google Drive if connected.
    /// </summary>
    private async Task SaveAndSyncConfigAsync()
    {
        await _configManager.SaveConfigAsync(_games);

        if (_syncEngine is null) return;

        try
        {
            await _syncEngine.UploadAppConfigAsync(ConfigManager.ConfigFileName);
            Log("Konfiguration in der Cloud gespeichert.");
        }
        catch (Exception ex)
        {
            Log($"[WARNUNG] Config-Upload fehlgeschlagen: {ex.Message}");
        }
    }

    private void SetActionsEnabled(bool enabled)
    {
        _isRunning           = !enabled;
        BtnNewGame.IsEnabled  = enabled;
        BtnEdit.IsEnabled     = enabled;
        BtnRemove.IsEnabled   = enabled;
        GameListBox.IsHitTestVisible = enabled;

        // BtnPlay.IsEnabled is controlled by {Binding IsPlayable} — don't touch it here.
        // Only update the label to signal the running state.
        BtnPlay.Content = enabled ? "SPIEL STARTEN" : "Spiel läuft...";
    }

    private void SetStatus(bool connected, bool error = false)
    {
        if (error)
        {
            StatusDot.Fill  = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            StatusText.Text = "Verbindung fehlgeschlagen";
        }
        else if (connected)
        {
            StatusDot.Fill  = new SolidColorBrush(Color.FromRgb(0x2E, 0xCC, 0x71));
            StatusText.Text = "Google Drive verbunden";
        }
        else
        {
            StatusDot.Fill  = new SolidColorBrush(Color.FromRgb(0xF3, 0x9C, 0x12));
            StatusText.Text = "Verbinde...";
        }
    }

    // ── Logout hover ─────────────────────────────────────────────────────────

    private void StatusArea_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_driveService is null) return;
        StatusRow.Visibility = Visibility.Collapsed;
        BtnLogout.Visibility = Visibility.Visible;
    }

    private void StatusArea_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        BtnLogout.Visibility = Visibility.Collapsed;
        StatusRow.Visibility = Visibility.Visible;
    }

    private async void BtnLogout_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "Google-Konto trennen?\nDie App öffnet danach den Browser zur Neuanmeldung.",
            "Abmelden", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes) return;

        GoogleDriveAuthManager.SignOut();
        _driveService = null;
        _syncEngine   = null;
        SetActionsEnabled(false);

        BtnLogout.Visibility = Visibility.Collapsed;
        StatusRow.Visibility = Visibility.Visible;
        SetStatus(connected: false);

        Log("Abgemeldet. Starte neue Anmeldung...");
        try
        {
            _driveService = await new GoogleDriveAuthManager().GetDriveServiceAsync();
            _syncEngine   = new GoogleDriveSyncEngine(_driveService);
            Log("Google Drive verbunden. Bereit.");
            SetStatus(connected: true);
            SetActionsEnabled(true);
        }
        catch (Exception ex)
        {
            Log($"[FEHLER] Authentifizierung: {ex.Message}");
            SetStatus(connected: false, error: true);
        }
    }

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => Log(message));
            return;
        }

        LogText.Inlines.Add($"[{DateTime.Now:HH:mm:ss}] {message}\n");
        LogScrollViewer.ScrollToEnd();
    }
}
