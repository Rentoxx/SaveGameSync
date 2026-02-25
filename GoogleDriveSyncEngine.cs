using Google.Apis.Download;
using Google.Apis.Drive.v3;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SaveGameSync;

public class GoogleDriveSyncEngine(DriveService driveService)
{
    private const string RootFolderName   = "SaveGameSync";
    private const string SystemFolderName = "SaveGameSync_System";
    private const string MimeType         = "application/octet-stream";

    private string? _systemFolderId;

    // -------------------------------------------------------------------------
    // Folder management
    // -------------------------------------------------------------------------

    public async Task<string> GetOrCreateGameFolderAsync(string gameFolderName)
    {
        var rootId = await GetOrCreateFolderAsync(RootFolderName, parentId: null);
        return await GetOrCreateFolderAsync(gameFolderName, parentId: rootId);
    }

    private async Task<string> GetOrCreateSystemFolderAsync()
    {
        if (_systemFolderId is not null) return _systemFolderId;
        var rootId = await GetOrCreateFolderAsync(RootFolderName, parentId: null);
        _systemFolderId = await GetOrCreateFolderAsync(SystemFolderName, parentId: rootId);
        return _systemFolderId;
    }

    private async Task<string> GetOrCreateFolderAsync(string folderName, string? parentId)
    {
        var query = $"mimeType='application/vnd.google-apps.folder' " +
                    $"and name='{folderName}' and trashed=false";

        if (parentId != null)
            query += $" and '{parentId}' in parents";

        var listRequest = driveService.Files.List();
        listRequest.Q        = query;
        listRequest.Fields   = "files(id)";
        listRequest.PageSize = 1;

        var result = await listRequest.ExecuteAsync();

        if (result.Files.Count > 0)
            return result.Files[0].Id;

        var folderMetadata = new DriveFile
        {
            Name     = folderName,
            MimeType = "application/vnd.google-apps.folder",
            Parents  = parentId != null ? [parentId] : null
        };

        var createRequest = driveService.Files.Create(folderMetadata);
        createRequest.Fields = "id";
        var folder = await createRequest.ExecuteAsync();

        return folder.Id;
    }

    // -------------------------------------------------------------------------
    // App config sync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Downloads games.json from the cloud if the cloud version is newer (or
    /// the local file does not exist yet). Returns true if a download occurred.
    /// </summary>
    public async Task<bool> DownloadAppConfigAsync(string localConfigPath)
    {
        var folderId = await GetOrCreateSystemFolderAsync();
        var fileName = Path.GetFileName(localConfigPath);

        var searchRequest = driveService.Files.List();
        searchRequest.Q        = $"name='{fileName}' and '{folderId}' in parents and trashed=false";
        searchRequest.Fields   = "files(id, modifiedTime)";
        searchRequest.PageSize = 1;

        var result = await searchRequest.ExecuteAsync();
        if (result.Files.Count == 0) return false;

        var cloudFile     = result.Files[0];
        var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;
        var localModified = GetLocalModifiedTime(localConfigPath);

        if (localModified >= cloudModified) return false;

        var dir = Path.GetDirectoryName(localConfigPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        await DownloadToFileAsync(driveService.Files.Get(cloudFile.Id), localConfigPath);
        return true;
    }

    /// <summary>
    /// Uploads the local games.json to the cloud (create or update).
    /// </summary>
    public async Task UploadAppConfigAsync(string localConfigPath)
    {
        if (!File.Exists(localConfigPath)) return;

        var folderId = await GetOrCreateSystemFolderAsync();
        var fileName = Path.GetFileName(localConfigPath);

        var searchRequest = driveService.Files.List();
        searchRequest.Q        = $"name='{fileName}' and '{folderId}' in parents and trashed=false";
        searchRequest.Fields   = "files(id)";
        searchRequest.PageSize = 1;

        var searchResult = await searchRequest.ExecuteAsync();

        await using var fileStream = new FileStream(localConfigPath, FileMode.Open, FileAccess.Read);
        const string jsonMime = "application/json";

        if (searchResult.Files.Count > 0)
        {
            var updateRequest = driveService.Files.Update(
                new DriveFile(), searchResult.Files[0].Id, fileStream, jsonMime);
            await updateRequest.UploadAsync();
        }
        else
        {
            var createMetadata = new DriveFile { Name = fileName, Parents = [folderId] };
            var createRequest  = driveService.Files.Create(createMetadata, fileStream, jsonMime);
            await createRequest.UploadAsync();
        }
    }

    // -------------------------------------------------------------------------
    // Savegame download – granular delta per file
    // -------------------------------------------------------------------------

    /// <summary>
    /// Downloads savegame(s) from Drive when the cloud version is newer.
    /// Single files: one timestamp comparison.
    /// Directories:  per-file delta — only downloads files missing or outdated locally.
    /// Returns a human-readable status summary.
    /// </summary>
    public async Task<string> DownloadLatestSavegameAsync(string localPath, string folderId)
    {
        return IsDirectory(localPath)
            ? await DownloadDirectoryAsync(localPath, folderId)
            : await DownloadSingleFileAsync(localPath, folderId);
    }

    private async Task<string> DownloadSingleFileAsync(string localPath, string folderId)
    {
        var fileName      = Path.GetFileName(localPath);
        var searchRequest = driveService.Files.List();
        searchRequest.Q        = $"name='{fileName}' and '{folderId}' in parents and trashed=false";
        searchRequest.Fields   = "files(id, modifiedTime)";
        searchRequest.PageSize = 1;

        var result = await searchRequest.ExecuteAsync();
        if (result.Files.Count == 0)
            return $"{fileName}: Keine Cloud-Version gefunden -> Nichts getan";

        var cloudFile     = result.Files[0];
        var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;
        var localModified = GetLocalModifiedTime(localPath);

        if (localModified >= cloudModified)
            return $"{fileName}: Lokal bereits aktuell -> Download übersprungen";

        var dir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        await DownloadToFileAsync(driveService.Files.Get(cloudFile.Id), localPath);
        return $"{fileName}: Cloud war neuer -> Heruntergeladen";
    }

    private async Task<string> DownloadDirectoryAsync(string localPath, string folderId)
    {
        Directory.CreateDirectory(localPath);

        var cloudFiles = await FetchDriveFilesAsync(folderId);
        int downloaded = 0, skipped = 0;

        foreach (var (name, cloudFile) in cloudFiles)
        {
            var localFilePath = Path.Combine(localPath, name);
            var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;
            var localModified = GetLocalModifiedTime(localFilePath);

            if (localModified >= cloudModified)
            {
                skipped++;
                continue;
            }

            await DownloadToFileAsync(driveService.Files.Get(cloudFile.Id), localFilePath);
            downloaded++;
        }

        return $"{downloaded} Datei(en) heruntergeladen, {skipped} bereits aktuell";
    }

    // -------------------------------------------------------------------------
    // Savegame upload – granular delta per file
    // -------------------------------------------------------------------------

    /// <summary>
    /// Uploads savegame(s) to Drive when the local version is newer.
    /// Single files: one timestamp comparison, skips if cloud is current.
    /// Directories:  fetches Drive file listing once, then uploads only changed/new files.
    /// Returns a human-readable status summary.
    /// </summary>
    public async Task<string> UploadOrUpdateSavegameAsync(string localPath, string folderId)
    {
        return IsDirectory(localPath)
            ? await UploadDirectoryAsync(localPath, folderId)
            : await UploadSingleFileAsync(localPath, folderId);
    }

    private async Task<string> UploadSingleFileAsync(string localPath, string folderId)
    {
        var fileName      = Path.GetFileName(localPath);
        var localModified = File.GetLastWriteTimeUtc(localPath);

        var searchRequest = driveService.Files.List();
        searchRequest.Q        = $"name='{fileName}' and '{folderId}' in parents and trashed=false";
        searchRequest.Fields   = "files(id, modifiedTime)";
        searchRequest.PageSize = 1;

        var result = await searchRequest.ExecuteAsync();

        if (result.Files.Count > 0)
        {
            var cloudFile     = result.Files[0];
            var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;

            if (localModified <= cloudModified)
                return $"Keine lokalen Änderungen an {fileName} -> Upload übersprungen";

            await using var stream = new FileStream(localPath, FileMode.Open, FileAccess.Read);
            var updateRequest = driveService.Files.Update(new DriveFile(), cloudFile.Id, stream, MimeType);
            await updateRequest.UploadAsync();
            return $"{fileName}: Hochgeladen (aktualisiert)";
        }
        else
        {
            await using var stream = new FileStream(localPath, FileMode.Open, FileAccess.Read);
            var createMetadata = new DriveFile { Name = fileName, Parents = [folderId] };
            var createRequest  = driveService.Files.Create(createMetadata, stream, MimeType);
            await createRequest.UploadAsync();
            return $"{fileName}: Hochgeladen (neu)";
        }
    }

    private async Task<string> UploadDirectoryAsync(string localPath, string folderId)
    {
        var cloudFiles = await FetchDriveFilesAsync(folderId);
        int uploaded = 0, skipped = 0;

        foreach (var localFilePath in Directory.GetFiles(localPath))
        {
            var fileName      = Path.GetFileName(localFilePath);
            var localModified = File.GetLastWriteTimeUtc(localFilePath);

            if (cloudFiles.TryGetValue(fileName, out var cloudFile))
            {
                var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;
                if (localModified <= cloudModified)
                {
                    skipped++;
                    continue;
                }

                await using var stream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read);
                var updateRequest = driveService.Files.Update(new DriveFile(), cloudFile.Id, stream, MimeType);
                await updateRequest.UploadAsync();
                uploaded++;
            }
            else
            {
                await using var stream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read);
                var createMetadata = new DriveFile { Name = fileName, Parents = [folderId] };
                var createRequest  = driveService.Files.Create(createMetadata, stream, MimeType);
                await createRequest.UploadAsync();
                uploaded++;
            }
        }

        return $"{uploaded} Datei(en) hochgeladen, {skipped} übersprungen";
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Fetches all non-folder files in a Drive folder as a Name→DriveFile dictionary.
    /// Uses a single API call (up to 1000 files) to avoid per-file round-trips.
    /// </summary>
    private async Task<Dictionary<string, DriveFile>> FetchDriveFilesAsync(string folderId)
    {
        var listRequest = driveService.Files.List();
        listRequest.Q        = $"'{folderId}' in parents " +
                               $"and mimeType!='application/vnd.google-apps.folder' " +
                               $"and trashed=false";
        listRequest.Fields   = "files(id, name, modifiedTime)";
        listRequest.PageSize = 1000;

        var result = await listRequest.ExecuteAsync();
        return result.Files.ToDictionary(f => f.Name, f => f);
    }

    private static bool IsDirectory(string localPath)
    {
        if (Directory.Exists(localPath)) return true;
        if (File.Exists(localPath))      return false;
        return !Path.HasExtension(localPath);
    }

    private static DateTime GetLocalModifiedTime(string localPath)
    {
        if (File.Exists(localPath))      return File.GetLastWriteTimeUtc(localPath);
        if (Directory.Exists(localPath)) return Directory.GetLastWriteTimeUtc(localPath);
        return DateTime.MinValue;
    }

    private static async Task DownloadToFileAsync(FilesResource.GetRequest request, string destPath)
    {
        await using var stream   = new FileStream(destPath, FileMode.Create, FileAccess.Write);
        var             progress = await request.DownloadAsync(stream);

        if (progress.Status != DownloadStatus.Completed)
            throw new Exception($"Download fehlgeschlagen: {progress.Exception?.Message}");
    }
}
