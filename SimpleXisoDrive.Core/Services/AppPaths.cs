namespace SimpleXisoDrive.Core.Services;

/// <summary>
/// Resolves the writable directory used for rolling logs and local error reports. Portable
/// builds keep those files next to the executable; installed packages (deb/rpm) and AppImage
/// mounts fall back to the per-user application-data directory.
/// </summary>
internal static class AppPaths
{
    private static readonly Lazy<string> DataDirectoryLazy = new(ResolveDataDirectory);

    /// <summary>
    /// Gets the directory used for logs and local error reports.
    /// </summary>
    public static string DataDirectory => DataDirectoryLazy.Value;

    /// <summary>
    /// Gets the rolling log directory.
    /// </summary>
    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>
    /// Gets the local bug-report log path.
    /// </summary>
    public static string ErrorLogPath => Path.Combine(DataDirectory, "error.log");

    /// <summary>
    /// Gets the last-resort logging-error path.
    /// </summary>
    public static string CriticalErrorLogPath => Path.Combine(DataDirectory, "critical_error.log");

    private static string ResolveDataDirectory()
    {
        var baseDirectory = AppContext.BaseDirectory;
        if (CanWrite(baseDirectory))
        {
            return baseDirectory;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var userDirectory = Path.Combine(localAppData, "SimpleXisoDrive");
            if (CanWrite(userDirectory))
            {
                return userDirectory;
            }
        }

        return Path.Combine(Path.GetTempPath(), "SimpleXisoDrive");
    }

    private static bool CanWrite(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException)
        {
            return false;
        }
    }
}
