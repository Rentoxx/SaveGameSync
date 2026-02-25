using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Util.Store;

namespace SaveGameSync;

public class GoogleDriveAuthManager
{
    private const string TokenStorePath = "Token";
    private const string CredentialsFileName = "credentials.json";

    public async Task<DriveService> GetDriveServiceAsync()
    {
        if (!File.Exists(CredentialsFileName))
        {
            throw new FileNotFoundException(
                $"Die Datei '{CredentialsFileName}' wurde nicht gefunden. " +
                "Bitte lege die OAuth 2.0-Zugangsdaten aus der Google Cloud Console " +
                $"als '{CredentialsFileName}' im Ausführungsverzeichnis ab.",
                CredentialsFileName);
        }

        UserCredential credential;

        await using var stream = new FileStream(CredentialsFileName, FileMode.Open, FileAccess.Read);

        credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            GoogleClientSecrets.FromStream(stream).Secrets,
            [DriveService.ScopeConstants.DriveFile],
            user: "user",
            CancellationToken.None,
            new FileDataStore(Path.Combine(AppContext.BaseDirectory, TokenStorePath), fullPath: true));

        var service = new DriveService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "SaveGameSync"
        });

        return service;
    }

    public static void SignOut()
    {
        var tokenPath = Path.Combine(AppContext.BaseDirectory, TokenStorePath);
        if (Directory.Exists(tokenPath))
            Directory.Delete(tokenPath, recursive: true);
    }
}
