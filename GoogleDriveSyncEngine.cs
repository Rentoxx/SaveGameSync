using System.IO.Compression;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SaveGameSync;

public class GoogleDriveSyncEngine(DriveService driveService)
{
    private const string RootFolderName = "SaveGameSync";
    private const string MimeType = "application/octet-stream";

    // -------------------------------------------------------------------------
    // Folder management
    // -------------------------------------------------------------------------

    public async Task<string> GetOrCreateGameFolderAsync(string gameFolderName)
    {
        var rootId = await GetOrCreateFolderAsync(RootFolderName, parentId: null);
        return await GetOrCreateFolderAsync(gameFolderName, parentId: rootId);
    }

    private async Task<string> GetOrCreateFolderAsync(string folderName, string? parentId)
    {
        var query = $"mimeType='application/vnd.google-apps.folder' " +
                    $"and name='{folderName}' and trashed=false";

        if (parentId != null)
            query += $" and '{parentId}' in parents";

        var listRequest = driveService.Files.List();
        listRequest.Q = query;
        listRequest.Fields = "files(id)";
        listRequest.PageSize = 1;

        var result = await listRequest.ExecuteAsync();

        if (result.Files.Count > 0)
            return result.Files[0].Id;

        var folderMetadata = new DriveFile
        {
            Name = folderName,
            MimeType = "application/vnd.google-apps.folder",
            Parents = parentId != null ? [parentId] : null
        };

        var createRequest = driveService.Files.Create(folderMetadata);
        createRequest.Fields = "id";
        var folder = await createRequest.ExecuteAsync();

        return folder.Id;
    }

    // -------------------------------------------------------------------------
    // Download
    // -------------------------------------------------------------------------

    /// <summary>
    /// Downloads the savegame from Drive if the cloud version is newer than the
    /// local one (or the local path does not exist yet).
    /// Returns a human-readable status string.
    /// </summary>
    public async Task<string> DownloadLatestSavegameAsync(string localPath, string folderId)
    {
        var isDir = IsDirectory(localPath);
        var cloudFileName = BuildCloudFileName(localPath, isDir);

        var searchRequest = driveService.Files.List();
        searchRequest.Q = $"name='{cloudFileName}' and '{folderId}' in parents and trashed=false";
        searchRequest.Fields = "files(id, modifiedTime)";
        searchRequest.PageSize = 1;

        var searchResult = await searchRequest.ExecuteAsync();

        if (searchResult.Files.Count == 0)
            return "Keine Cloud-Version gefunden -> Nichts getan";

        var cloudFile = searchResult.Files[0];
        var cloudModified = cloudFile.ModifiedTimeDateTimeOffset?.UtcDateTime ?? DateTime.MinValue;
        var localModified = GetLocalModifiedTime(localPath);

        if (localModified >= cloudModified)
            return "Lokal ist aktuell -> Nichts getan";

        var downloadRequest = driveService.Files.Get(cloudFile.Id);

        if (isDir)
        {
            var tempZip = Path.Combine(Path.GetTempPath(), cloudFileName);
            try
            {
                await DownloadToFileAsync(downloadRequest, tempZip);

                if (Directory.Exists(localPath))
                    Directory.Delete(localPath, recursive: true);

                ZipFile.ExtractToDirectory(tempZip, localPath);
            }
            finally
            {
                if (File.Exists(tempZip))
                    File.Delete(tempZip);
            }
        }
        else
        {
            var dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            await DownloadToFileAsync(downloadRequest, localPath);
        }

        return $"Cloud war neuer ({cloudModified:u}) -> Heruntergeladen";
    }

    // -------------------------------------------------------------------------
    // Upload
    // -------------------------------------------------------------------------

    /// <summary>
    /// Uploads a file or directory. Directories are zipped to a temp file first.
    /// Performs an update if the cloud file already exists, otherwise creates it.
    /// </summary>
    public async Task UploadOrUpdateSavegameAsync(string localPath, string folderId)
    {
        var isDir = IsDirectory(localPath);
        var cloudFileName = BuildCloudFileName(localPath, isDir);
        string uploadFilePath;
        bool isTempZip = false;

        if (isDir)
        {
            uploadFilePath = Path.Combine(Path.GetTempPath(), cloudFileName);
            ZipFile.CreateFromDirectory(localPath, uploadFilePath,
                CompressionLevel.Fastest, includeBaseDirectory: false);
            isTempZip = true;
        }
        else
        {
            uploadFilePath = localPath;
        }

        try
        {
            var searchRequest = driveService.Files.List();
            searchRequest.Q = $"name='{cloudFileName}' and '{folderId}' in parents and trashed=false";
            searchRequest.Fields = "files(id)";
            searchRequest.PageSize = 1;

            var searchResult = await searchRequest.ExecuteAsync();

            await using var fileStream = new FileStream(uploadFilePath, FileMode.Open, FileAccess.Read);

            if (searchResult.Files.Count > 0)
            {
                var existingFileId = searchResult.Files[0].Id;
                var updateRequest = driveService.Files.Update(
                    new DriveFile(), existingFileId, fileStream, MimeType);
                await updateRequest.UploadAsync();
            }
            else
            {
                var createMetadata = new DriveFile
                {
                    Name = cloudFileName,
                    Parents = [folderId]
                };
                var createRequest = driveService.Files.Create(createMetadata, fileStream, MimeType);
                await createRequest.UploadAsync();
            }
        }
        finally
        {
            if (isTempZip && File.Exists(uploadFilePath))
                File.Delete(uploadFilePath);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Checks whether localPath is (or should be treated as) a directory.
    /// Priority: filesystem check, fallback: paths without an extension are directories.
    /// </summary>
    private static bool IsDirectory(string localPath)
    {
        if (Directory.Exists(localPath)) return true;
        if (File.Exists(localPath)) return false;
        return !Path.HasExtension(localPath);
    }

    private static string BuildCloudFileName(string localPath, bool isDir)
    {
        var baseName = Path.GetFileName(
            localPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return isDir ? baseName + ".zip" : baseName;
    }

    private static DateTime GetLocalModifiedTime(string localPath)
    {
        if (File.Exists(localPath))      return File.GetLastWriteTimeUtc(localPath);
        if (Directory.Exists(localPath)) return Directory.GetLastWriteTimeUtc(localPath);
        return DateTime.MinValue;
    }

    private static async Task DownloadToFileAsync(FilesResource.GetRequest request, string destPath)
    {
        await using var stream = new FileStream(destPath, FileMode.Create, FileAccess.Write);
        var progress = await request.DownloadAsync(stream);

        if (progress.Status != DownloadStatus.Completed)
            throw new Exception($"Download fehlgeschlagen: {progress.Exception?.Message}");
    }
}
