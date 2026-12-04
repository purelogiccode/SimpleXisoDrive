using Serilog;
using SimpleXisoDrive.Core.Interfaces;
using XISOSharp;
using XISOSharp.Models;

namespace SimpleXisoDrive.Core.Vfs;

/// <summary>
/// Provides a read-only virtual file system view over an Xbox ISO/XISO image,
/// resolving paths to directory entries and serving file data to the Dokan layer.
/// </summary>
/// <remarks>
/// All XDVDFS parsing is delegated to the XISOSharp library. Path-based images
/// (including GOD/SVOD sets) use a keep-open <see cref="XisoImage"/> facade
/// (one shared image handle for the lifetime of the mount); images embedded in
/// another container, such as a ZArchive, are read through the
/// <see cref="XisoReader"/> stream APIs.
/// </remarks>
internal sealed class XisoVfsVolume : IVfsVolume
{
    /// <summary>The XDVDFS sector size in bytes; always 2048.</summary>
    private const int SectorSize = 2048;

    /// <summary>Raw XDVDFS attribute byte for a directory entry.</summary>
    private const byte DirectoryAttribute = 0x10;

    /// <summary>Maximum number of cached path entries before new entries stop being stored.</summary>
    private const int EntryCacheLimit = 4096;

    /// <summary>Maximum number of cached directory listings before new listings stop being stored.</summary>
    private const int ChildrenCacheLimit = 512;

    private readonly XisoImage? _image;
    private readonly Stream? _stream;
    private readonly string _displayName;
    private readonly VolumeInfo _volume;
    private readonly Lock _streamLock = new();

    // Ordinal keys keep case-distinct names apart on case-sensitive file systems;
    // Windows can still look a name up with any case because the library lookup
    // itself is case-insensitive and each spelling is cached separately.
    private readonly BoundedCache<string, XisoEntry> _entryCache = new(EntryCacheLimit,
        StringComparer.Ordinal);

    private readonly BoundedCache<string, List<IVfsEntry>> _childrenCache =
        new(ChildrenCacheLimit, StringComparer.Ordinal);

    private bool _disposed;

    /// <inheritdoc />
    public ulong VolumeSize => (ulong)_volume.FileLength;

    /// <inheritdoc />
    public DateTime VolumeCreationTime => _volume.CreationTime?.LocalDateTime ?? DateTime.MinValue;

    /// <inheritdoc />
    public string VolumeLabel => "XBOX_ISO";

    /// <inheritdoc />
    public string FileSystemName => "XDVDFS";

    /// <summary>
    /// Initializes a new instance of the <see cref="XisoVfsVolume"/> class for the specified ISO file.
    /// </summary>
    /// <param name="isoPath">The path to the Xbox ISO file to open.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="isoPath"/> is <see langword="null"/> or empty.</exception>
    /// <exception cref="InvalidImageException">Thrown when the file is not a valid Xbox ISO image.</exception>
    public XisoVfsVolume(string isoPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(isoPath);

        _displayName = isoPath;

        // XisoImage.Open reports detection failures (including a missing file) as
        // XisoFormatException; preserve the front end's missing-file contract.
        if (!File.Exists(isoPath) && !Directory.Exists(isoPath))
        {
            throw new FileNotFoundException($"Image not found: {isoPath}", isoPath);
        }

        try
        {
            try
            {
                // XisoImage keeps one decompressed view open for the mount lifetime;
                // ReadWrite sharing lets scanners/indexers keep the file open too.
                // GOD/SVOD headers and their .data folders are routed through
                // XisoImageSource.OpenRead by the facade.
                _image = XisoImage.Open(isoPath, new XisoImageOptions
                {
                    Share = FileShare.ReadWrite,
                });
            }
            catch (Exception ex) when (ex is XisoFormatException or InvalidDataException or EndOfStreamException
                or NotSupportedException)
            {
                // XISOSharp reports non-disc containers (for example a single-file
                // STFS package) as NotSupportedException; normalize it so the factory
                // can add format-specific guidance.
                Log.Debug(ex, "Invalid Xbox image '{ImagePath}'", isoPath);
                throw new InvalidImageException($"'{isoPath}' is not a valid Xbox ISO/XISO image.", ex);
            }

            try
            {
                _volume = _image.Volume;
            }
            catch (Exception ex)
            {
                // The facade already opened the image handle; never leak it when the
                // volume descriptor cannot be read.
                Log.Debug(ex, "Failed to read the volume descriptor of '{ImagePath}'", isoPath);
                _image.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            // The factory logs the user-visible error; keep the full detail in the debug log.
            Log.Debug(ex, "Failed to open Xbox ISO image '{ImagePath}'", isoPath);
            throw;
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XisoVfsVolume"/> class over an already-open stream.
    /// Used to mount an XISO image embedded inside a ZArchive. The volume takes ownership of the stream.
    /// </summary>
    /// <param name="stream">A seekable, read-only stream positioned at the start of the image.</param>
    /// <param name="displayName">The display name used in log and error messages.</param>
    /// <exception cref="InvalidImageException">Thrown when the stream is not a valid Xbox ISO image.</exception>
    internal XisoVfsVolume(Stream stream, string displayName)
    {
        ArgumentNullException.ThrowIfNull(stream);

        _stream = stream;
        _displayName = displayName;

        try
        {
            _volume = XisoReader.GetVolumeInfo(stream, displayName);
        }
        catch (Exception ex) when (ex is XisoFormatException or InvalidDataException or EndOfStreamException)
        {
            DisposeStream(stream);
            Log.Debug(ex, "Invalid Xbox ISO image '{ImagePath}'", displayName);
            throw new InvalidImageException($"Failed to read Xbox ISO: {ex.Message}", ex);
        }
        catch (Exception ex)
        {
            // I/O and other environment failures keep their natural type, matching the
            // path-based constructor; only genuinely invalid images are remapped. Logged
            // at Debug so an expected read failure does not auto-report as a bug.
            DisposeStream(stream);
            Log.Debug(ex, "Failed to read Xbox ISO image '{ImagePath}'", displayName);
            throw;
        }

        if (!_volume.IsValid)
        {
            DisposeStream(stream);
            // An invalid input, matching the path-based constructor and the front ends.
            Log.Debug("XDVDFS magic string not found in '{ImagePath}'", displayName);
            throw new InvalidImageException("XDVDFS magic string not found.");
        }
    }

    private static void DisposeStream(Stream stream)
    {
        try
        {
            stream.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to dispose image stream");
        }
    }

    /// <inheritdoc />
    public IVfsEntry? GetEntry(string path)
    {
        try
        {
            return GetEntryInternal(path);
        }
        catch (Exception ex) when (XisoPathNotFound.Is(ex))
        {
            // Windows probes paths that do not exist in the image (for example
            // "\System Volume Information"); a lookup miss is a normal outcome,
            // so it must not be reported as an application error.
            Log.Debug(ex, "GetEntry: '{Path}' does not exist in the image", path);
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GetEntry failed for '{Path}'", path);
            return null;
        }
    }

    private XisoEntry? GetEntryInternal(string path)
    {
        var normalizedPath = NormalizePath(path);

        if (_entryCache.TryGetValue(normalizedPath, out var cachedEntry))
        {
            return cachedEntry;
        }

        if (string.Equals(normalizedPath, "\\", StringComparison.Ordinal))
        {
            return CacheEntry(normalizedPath, new XisoEntry(string.Empty, isDirectory: true, size: 0,
                _volume.RootDirSector, DirectoryAttribute, node: null));
        }

        var libraryPath = XisoExplorer.Normalize(normalizedPath);

        XisoEntry? entry;
        if (_image is not null)
        {
            var node = _image.GetNode(libraryPath);
            entry = node is null
                ? null
                : new XisoEntry(node.Name, node.IsDirectory, node.Size, node.StartSector, node.Attributes, node);
        }
        else
        {
            EntryInfo? info;
            lock (_streamLock)
            {
                info = XisoReader.GetEntryInfo(_stream!, _displayName, libraryPath);
            }

            entry = info is null
                ? null
                : new XisoEntry(info.Name, info.IsDirectory, info.FileSize, info.StartSector, info.Attributes,
                    node: null);
        }

        return entry is null ? null : CacheEntry(normalizedPath, entry);
    }

    private XisoEntry CacheEntry(string normalizedPath, XisoEntry entry)
    {
        _entryCache.Set(normalizedPath, entry);
        return entry;
    }

    /// <inheritdoc />
    public IEnumerable<IVfsEntry> GetFolderList(string path)
    {
        var normalizedPath = NormalizePath(path);

        if (_childrenCache.TryGetValue(normalizedPath, out var cachedChildren))
        {
            return cachedChildren;
        }

        try
        {
            if (GetEntryInternal(normalizedPath) is not { IsDirectory: true })
            {
                return [];
            }

            var libraryPath = XisoExplorer.Normalize(normalizedPath);
            var children = new List<IVfsEntry>();

            if (_image is not null)
            {
                foreach (var node in _image.List(libraryPath))
                {
                    var child = new XisoEntry(node.Name, node.IsDirectory, node.Size, node.StartSector, node.Attributes,
                        node);
                    CacheEntry(CombinePath(normalizedPath, node.Name), child);
                    children.Add(child);
                }
            }
            else
            {
                IReadOnlyList<EntryInfo> entries;
                lock (_streamLock)
                {
                    entries = XisoReader.ListDirectory(_stream!, _displayName, libraryPath);
                }

                foreach (var info in entries)
                {
                    var child = new XisoEntry(info.Name, info.IsDirectory, info.FileSize, info.StartSector,
                        info.Attributes, node: null);
                    CacheEntry(CombinePath(normalizedPath, info.Name), child);
                    children.Add(child);
                }
            }

            _childrenCache.Set(normalizedPath, children);
            Log.Debug("[GetFolderList] Cached {Count} children for '{NormalizedPath}'", children.Count,
                normalizedPath);
            return children;
        }
        catch (Exception ex) when (XisoPathNotFound.Is(ex))
        {
            // A directory that is not present in the image (or is a file) yields an
            // empty listing; Windows routinely probes directories that do not exist.
            Log.Debug(ex, "GetFolderList: '{Path}' is not a directory in the image", path);
            return [];
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GetFolderList failed for '{Path}'", path);
            return [];
        }
    }

    /// <inheritdoc />
    public int ReadFile(IVfsEntry entry, Span<byte> buffer, long offset)
    {
        try
        {
            if (entry is not XisoEntry { IsDirectory: false } xisoEntry || offset < 0 || offset >= xisoEntry.Size ||
                buffer.IsEmpty)
            {
                return 0;
            }

            var bytesToRead = (int)Math.Min(buffer.Length, xisoEntry.Size - offset);

            if (_image is not null && xisoEntry.Node is not null)
            {
                using var fileStream = _image.OpenReadStream(xisoEntry.Node.FullPath);
                fileStream.Seek(offset, SeekOrigin.Begin);
                return ReadFully(fileStream, buffer[..bytesToRead]);
            }

            lock (_streamLock)
            {
                var position = _volume.DiscLseek + ((long)xisoEntry.StartSector * SectorSize) + offset;
                if (position >= _stream!.Length)
                {
                    throw new IOException(
                        $"The image ends before the data of '{xisoEntry.FileName}' at offset {offset}.");
                }

                _stream.Seek(position, SeekOrigin.Begin);
                return ReadFully(_stream, buffer[..bytesToRead]);
            }
        }
        catch (Exception ex)
        {
            // A read failure must not look like EOF: propagate it so the mount layers
            // can return DokanResult.Error / -EIO instead of a silent truncation.
            Log.Debug(ex, "XisoVfsVolume.ReadFile failed for {FileName}", entry.FileName);
            throw new IOException($"Failed to read '{entry.FileName}' from the image.", ex);
        }
    }

    private static int ReadFully(Stream stream, Span<byte> buffer)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = stream.Read(buffer[totalRead..]);
            if (read <= 0)
            {
                break;
            }

            totalRead += read;
        }

        if (totalRead < buffer.Length)
        {
            // A short read means the data is truncated; never let it look like EOF.
            throw new IOException($"The image ended after {totalRead} of {buffer.Length} requested bytes.");
        }

        return totalRead;
    }

    private static string NormalizePath(string path)
    {
        var normalizedPath = path.Replace('/', '\\').TrimEnd('\\');
        return string.IsNullOrEmpty(normalizedPath) ? "\\" : normalizedPath;
    }

    private static string CombinePath(string directory, string name)
    {
        return string.Equals(directory, "\\", StringComparison.Ordinal) ? "\\" + name : directory + "\\" + name;
    }

    /// <summary>
    /// Closes the underlying image handle.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _image?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "XisoVfsVolume.Dispose failed");
        }

        if (_stream is not null)
        {
            DisposeStream(_stream);
        }
    }

    /// <summary>
    /// A file or directory entry backed by an XISOSharp
    /// <see cref="ExplorerNode"/> (path-based images) or <see cref="EntryInfo"/> (stream-based images).
    /// </summary>
    private sealed class XisoEntry(
        string fileName,
        bool isDirectory,
        long size,
        uint startSector,
        byte rawAttributes,
        ExplorerNode? node) : IVfsEntry
    {
        /// <summary>
        /// Gets the explorer node used to open the entry's data stream, or
        /// <see langword="null"/> for stream-based volumes and the synthetic root.
        /// </summary>
        public ExplorerNode? Node { get; } = node;

        /// <summary>
        /// Gets the partition-relative sector where the entry's data begins.
        /// </summary>
        public uint StartSector { get; } = startSector;

        /// <summary>
        /// Gets the raw XDVDFS attribute byte of the entry.
        /// </summary>
        private byte RawAttributes { get; } = rawAttributes;

        /// <inheritdoc />
        public string FileName { get; } = fileName;

        /// <inheritdoc />
        public bool IsDirectory { get; } = isDirectory;

        /// <inheritdoc />
        public long Size { get; } = size;

        /// <inheritdoc />
        public FileAttributes GetWindowsAttributes()
        {
            return XisoAttributes.ToWindowsFileAttributes(RawAttributes);
        }
    }
}