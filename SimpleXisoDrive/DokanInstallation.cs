using System.Diagnostics;
using System.Runtime.InteropServices;
using Serilog;
using SimpleXisoDrive.Models;

namespace SimpleXisoDrive;

/// <summary>
/// Detects whether the Dokan runtime library and driver are installed, displaying
/// guidance when they are missing or too old.
/// </summary>
internal static class DokanInstallation
{
    /// <summary>
    /// The Dokan runtime export that DokanNet calls when it starts a mount.
    /// </summary>
    private const string RequiredRuntimeExport = "DokanRegisterWaitForFileSystemClosed";

    /// <summary>
    /// The first Dokan release that exports <see cref="RequiredRuntimeExport"/>.
    /// </summary>
    internal static readonly Version MinimumRuntimeVersion = new(2, 1, 0);

    /// <summary>
    /// Gets the expected path of the Dokan user-mode library (<c>dokan2.dll</c>).
    /// </summary>
    internal static string LibraryPath => Path.Combine(Environment.SystemDirectory, "dokan2.dll");

    /// <summary>
    /// Gets the expected path of the Dokan driver (<c>dokan2.sys</c>).
    /// </summary>
    internal static string DriverPath => Path.Combine(Environment.SystemDirectory, "drivers", "dokan2.sys");

    /// <summary>
    /// Checks the Dokan installation, printing guidance to the console when a component is
    /// missing or the runtime is too old.
    /// </summary>
    /// <returns>The detected installation state.</returns>
    public static DokanInstallationStatus Check()
    {
        try
        {
            return CheckCore();
        }
        catch (Exception ex)
        {
            // The probe itself failed (I/O or ACL error); that is not the same as a
            // confirmed missing installation, so do not trigger the install dialog.
            Log.Debug(ex, "Failed to check whether Dokan is installed");
            return DokanInstallationStatus.Unknown;
        }
    }

    private static DokanInstallationStatus CheckCore()
    {
        var dllExists = File.Exists(LibraryPath);
        var sysExists = File.Exists(DriverPath);

        if (!dllExists)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Error.WriteLine("Error: The Dokan runtime library (dokan2.dll) was not found.");
            Console.Error.WriteLine("");
            Console.Error.WriteLine("SimpleXisoDrive requires the Dokan User-Mode File System Library to operate.");
            Console.Error.WriteLine("");
            Console.Error.WriteLine("To fix this:");
            Console.Error.WriteLine($"  1. Download Dokan from: {DokanDownloadPrompt.ReleasesUrl}");
            Console.Error.WriteLine("  2. Install the package (the default installation includes dokan2.dll)");
            Console.Error.WriteLine("  3. Restart your computer if prompted");
            Console.Error.WriteLine("  4. Re-run SimpleXisoDrive");
            Console.Error.WriteLine("");
            Console.Error.WriteLine($"Expected file location: {LibraryPath}");

            // A missing runtime is an expected user-setup condition, not an
            // application error; log it below the bug-report threshold.
            Log.Information("Dokan is not installed: {DllPath} was not found.", LibraryPath);
            return DokanInstallationStatus.RuntimeMissing;
        }

        if (!HasRequiredExport())
        {
            var installedVersion = GetRuntimeVersionText();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Error.WriteLine("Error: The installed Dokan runtime library (dokan2.dll) is too old.");
            Console.Error.WriteLine("");
            Console.Error.WriteLine($"SimpleXisoDrive requires Dokan {MinimumRuntimeVersion} or newer.");
            if (installedVersion is not null)
            {
                Console.Error.WriteLine($"Installed version: {installedVersion}");
            }

            Console.Error.WriteLine("");
            Console.Error.WriteLine("To fix this:");
            Console.Error.WriteLine($"  1. Download the latest Dokan release from: {DokanDownloadPrompt.ReleasesUrl}");
            Console.Error.WriteLine("  2. Install it over the current version");
            Console.Error.WriteLine("  3. Restart your computer if prompted");
            Console.Error.WriteLine("  4. Re-run SimpleXisoDrive");
            Console.Error.WriteLine("");
            Console.Error.WriteLine($"Runtime library location: {LibraryPath}");

            // An outdated runtime is an expected user-setup condition, like a missing
            // one, so it stays below the bug-report threshold.
            Log.Information(
                "Dokan runtime is too old: {InstalledVersion}; Dokan {MinimumVersion} or newer is required.",
                installedVersion ?? "unknown",
                MinimumRuntimeVersion);
            return DokanInstallationStatus.RuntimeOutdated;
        }

        if (!sysExists)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Error.WriteLine("Warning: The Dokan driver (dokan2.sys) was not found.");
            Console.Error.WriteLine("Mounting may fail. Please reinstall Dokan if you encounter issues.");
            Log.Information("Dokan driver not installed: {SysPath} was not found.", DriverPath);
            return DokanInstallationStatus.DriverMissing;
        }

        Log.Information("Dokan check passed: {DllPath} found.", LibraryPath);
        return DokanInstallationStatus.Installed;
    }

    /// <summary>
    /// Gets the installed Dokan runtime version, when the file version metadata is available.
    /// </summary>
    /// <returns>The version text, or <see langword="null"/> when it cannot be read.</returns>
    internal static string? GetRuntimeVersionText()
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(LibraryPath);
            return string.IsNullOrWhiteSpace(info.FileVersion) ? info.ProductVersion : info.FileVersion;
        }
        catch (Exception ex)
        {
            // Version metadata is only used in guidance; a read failure must not block
            // the export-based compatibility check.
            Log.Debug(ex, "Could not read the Dokan runtime version from {DllPath}", LibraryPath);
            return null;
        }
    }

    /// <summary>
    /// Checks whether a native library exports the symbol DokanNet needs at mount time.
    /// </summary>
    /// <param name="libraryPath">The full path of the native library.</param>
    /// <param name="exportName">The exported symbol name.</param>
    /// <returns>
    /// <see langword="true"/> when the export exists, <see langword="false"/> when it is
    /// missing, or <see langword="null"/> when the library could not be loaded.
    /// </returns>
    internal static bool? HasExport(string libraryPath, string exportName)
    {
        if (!NativeLibrary.TryLoad(libraryPath, out var handle))
        {
            return null;
        }

        try
        {
            return NativeLibrary.TryGetExport(handle, exportName, out _);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    private static bool HasRequiredExport()
    {
        var result = HasExport(LibraryPath, RequiredRuntimeExport);
        if (result is null)
        {
            // The library exists but cannot be loaded (wrong architecture or missing
            // dependencies). Let the mount attempt report the load error instead of
            // misreporting the runtime as outdated.
            Log.Debug("Unable to load {DllPath} to inspect its exports.", LibraryPath);
            return true;
        }

        return result.Value;
    }
}
