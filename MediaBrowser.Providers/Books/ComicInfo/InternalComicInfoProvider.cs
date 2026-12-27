using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.Providers.Books.ComicInfo;

/// <summary>
/// Handles metadata for comics saved as <c>ComicInfo.xml</c> inside CBZ, CBR, CB7, or CBT archives.
/// </summary>
public class InternalComicInfoProvider : IComicProvider
{
    private readonly IFileSystem _fileSystem;
    private readonly IBookArchiveService _archiveService;
    private readonly ILogger<InternalComicInfoProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="InternalComicInfoProvider"/> class.
    /// </summary>
    /// <param name="fileSystem">Instance of the <see cref="IFileSystem"/> interface.</param>
    /// <param name="archiveService">Shared book/comic archive service.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{InternalComicInfoProvider}"/> interface.</param>
    public InternalComicInfoProvider(
        IFileSystem fileSystem,
        IBookArchiveService archiveService,
        ILogger<InternalComicInfoProvider> logger)
    {
        _logger = logger;
        _archiveService = archiveService;
        _fileSystem = fileSystem;
    }

    /// <inheritdoc />
    public async ValueTask<MetadataResult<Book>> ReadMetadata(ItemInfo info, IDirectoryService directoryService, CancellationToken cancellationToken)
    {
        var comicInfoXml = await LoadXml(info, cancellationToken).ConfigureAwait(false);

        if (comicInfoXml is null)
        {
            _logger.LogDebug("Could not load ComicInfo metadata for {Path} from XML file. No internal XML in comic archive.", info.Path);
            return new MetadataResult<Book> { HasMetadata = false };
        }

        var book = ComicInfoReader.ReadComicBookMetadata(comicInfoXml, out var extended);

        if (book is null)
        {
            return new MetadataResult<Book> { HasMetadata = false };
        }

        book.Path = info.Path;
        BookExtendedMetadataStore.MergeAndSave(book.GetInternalMetadataPath(), extended);

        var metadataResult = new MetadataResult<Book> { Item = book, HasMetadata = true };

        ComicInfoReader.ReadPeopleMetadata(comicInfoXml, metadataResult);
        ComicInfoReader.ReadCultureInfoInto(comicInfoXml, "ComicInfo/LanguageISO", cultureInfo => metadataResult.ResultLanguage = cultureInfo.TwoLetterISOLanguageName);

        return metadataResult;
    }

    /// <inheritdoc />
    public bool HasItemChanged(BaseItem item)
    {
        var file = GetComicBookFile(item.Path);

        if (file is null)
        {
            return false;
        }

        return file.Exists && _fileSystem.GetLastWriteTimeUtc(file) > item.DateLastSaved;
    }

    private async Task<XDocument?> LoadXml(ItemInfo info, CancellationToken cancellationToken)
    {
        var path = GetComicBookFile(info.Path)?.FullName;

        if (path is null)
        {
            return null;
        }

        try
        {
            var containerStream = await _archiveService.ReadInternalEntryAsync(path, ComicInfoReader.ComicRackMetaFile, cancellationToken).ConfigureAwait(false);
            if (containerStream is null)
            {
                return null;
            }

            await using (containerStream.ConfigureAwait(false))
            {
                return await XDocument.LoadAsync(containerStream, LoadOptions.None, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "could not load internal XML from {Path}", path);
            return null;
        }
    }

    private FileSystemMetadata? GetComicBookFile(string path)
    {
        var fileInfo = _fileSystem.GetFileSystemInfo(path);

        if (fileInfo.IsDirectory)
        {
            return null;
        }

        if (!BookArchiveSafety.SupportedComicExtensions.Contains(fileInfo.Extension))
        {
            return null;
        }

        return fileInfo;
    }
}
