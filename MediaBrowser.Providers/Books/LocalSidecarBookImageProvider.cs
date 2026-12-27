using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;

namespace MediaBrowser.Providers.Books;

/// <summary>
/// Detects local sidecar cover/poster/folder artwork placed alongside book/comic issues or series folders
/// before falling back to archive cover extraction.
/// </summary>
public sealed class LocalSidecarBookImageProvider : IDynamicImageProvider, IHasOrder
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];
    private static readonly string[] FolderCoverNames = ["cover", "poster", "folder"];

    private readonly IFileSystem _fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalSidecarBookImageProvider"/> class.
    /// </summary>
    /// <param name="fileSystem">Filesystem helper.</param>
    public LocalSidecarBookImageProvider(IFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    /// <inheritdoc />
    public string Name => "Local Book/Comic Sidecar Cover";

    /// <inheritdoc />
    public int Order => 0;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
    {
        yield return ImageType.Primary;
    }

    /// <inheritdoc />
    public Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
        {
            return Task.FromResult(new DynamicImageResponse { HasImage = false });
        }

        var sidecarPath = FindSidecarImagePath(item.Path);
        if (sidecarPath is null)
        {
            return Task.FromResult(new DynamicImageResponse { HasImage = false });
        }

        var stream = File.OpenRead(sidecarPath);
        var ext = Path.GetExtension(sidecarPath).ToLowerInvariant();
        var format = ext switch
        {
            ".jpg" or ".jpeg" => ImageFormat.Jpg,
            ".webp" => ImageFormat.Webp,
            ".bmp" => ImageFormat.Bmp,
            ".gif" => ImageFormat.Gif,
            _ => ImageFormat.Png
        };

        return Task.FromResult(new DynamicImageResponse
        {
            HasImage = true,
            Stream = stream,
            Format = format
        });
    }

    /// <summary>
    /// Finds a matching sidecar cover next to an issue file (<c>&lt;name&gt;.jpg</c>, <c>&lt;name&gt;-cover.jpg</c>, <c>&lt;name&gt;-poster.jpg</c>)
    /// or inside its folder (<c>cover.*</c>, <c>poster.*</c>, <c>folder.*</c>).
    /// </summary>
    /// <param name="itemPath">Path to the book/comic file.</param>
    /// <returns>The first matching image path, or <c>null</c>.</returns>
    public string? FindSidecarImagePath(string itemPath)
    {
        var directory = Path.GetDirectoryName(itemPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        var baseName = Path.GetFileNameWithoutExtension(itemPath);
        string[] issuePrefixes =
        [
            baseName,
            baseName + "-cover",
            baseName + "-poster"
        ];

        foreach (var prefix in issuePrefixes)
        {
            foreach (var ext in ImageExtensions)
            {
                var candidate = Path.Join(directory, prefix + ext);
                if (_fileSystem.FileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        foreach (var folderName in FolderCoverNames)
        {
            foreach (var ext in ImageExtensions)
            {
                var candidate = Path.Join(directory, folderName + ext);
                if (_fileSystem.FileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
