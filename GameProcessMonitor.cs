using System.Diagnostics;

namespace SaveGameSync;

public class GameProcessMonitor
{
    public async Task RunGameAndWaitAsync(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException(
                "ExecutablePath ist leer. Bitte games.json aktualisieren.", nameof(executablePath));

        // Resolve to an absolute path so GetDirectoryName is reliable.
        var fullPath    = Path.GetFullPath(executablePath);
        var workingDir  = Path.GetDirectoryName(fullPath) ?? string.Empty;

        Process process;

        try
        {
            process = Process.Start(new ProcessStartInfo
            {
                FileName         = fullPath,
                WorkingDirectory = workingDir,   // critical: game must run from its own dir
                UseShellExecute  = true
            }) ?? throw new InvalidOperationException(
                $"Prozess konnte nicht gestartet werden: '{fullPath}'");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Fehler beim Starten von '{fullPath}': {ex.Message}", ex);
        }

        // Wait for the direct/launcher process to finish.
        using (process)
        {
            process.EnableRaisingEvents = true;
            await process.WaitForExitAsync();
        }

        // Some games (and Windows 11 packaged apps) use a launcher that exits
        // immediately while the real process runs under a different PID.
        // Poll until no process with the same exe name is alive anymore.
        var exeName = Path.GetFileNameWithoutExtension(fullPath);
        Process[] remaining;

        do
        {
            remaining = Process.GetProcessesByName(exeName);

            if (remaining.Length == 0)
                break;

            await Task.WhenAll(remaining.Select(p =>
            {
                p.EnableRaisingEvents = true;
                return p.WaitForExitAsync();
            }));

            foreach (var p in remaining)
                p.Dispose();

        } while (Process.GetProcessesByName(exeName).Length > 0);
    }
}
