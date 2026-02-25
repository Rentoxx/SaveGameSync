using SaveGameSync;

try
{
    Console.WriteLine("Starte Google Drive Authentifizierung...");

    var authManager = new GoogleDriveAuthManager();
    var driveService = await authManager.GetDriveServiceAsync();

    Console.WriteLine("Login erfolgreich, DriveService initialisiert.");
    Console.WriteLine($"Verbunden als Anwendung: {driveService.ApplicationName}");
}
catch (FileNotFoundException ex)
{
    Console.Error.WriteLine($"[FEHLER] Konfigurationsdatei fehlt: {ex.Message}");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[FEHLER] Unerwarteter Fehler: {ex.Message}");
}
