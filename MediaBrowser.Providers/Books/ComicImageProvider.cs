using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.Providers.Books;

/// <summary>
/// Extracts the true cover page from comic archives (CBZ/CBR/CB7/CBT using natural sort and skipping OS junk)
/// and page 1 from PDF books via the shared <see cref="IBookArchiveService"/>.
/// </summary>
public class ComicImageProvider : IDynamicImageProvider, IHasOrder
{
    private readonly IBookArchiveService _archiveService;
    private readonly ILogger<ComicImageProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ComicImageProvider"/> class.
    /// </summary>
    /// <param name="archiveService">Shared book/comic archive service.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{ComicImageProvider}"/> interface.</param>
    public ComicImageProvider(IBookArchiveService archiveService, ILogger<ComicImageProvider> logger)
    {
        _archiveService = archiveService;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Comic Book Archive Cover Extractor";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public async Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        if (item is not Book book || string.IsNullOrWhiteSpace(book.Path))
        {
            return new DynamicImageResponse { HasImage = false };
        }

        var extension = Path.GetExtension(book.Path);
        if (!BookArchiveSafety.SupportedComicExtensions.Contains(extension)
            && !string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return new DynamicImageResponse { HasImage = false };
        }

        try
        {
            var extracted = await _archiveService.ExtractCoverAsync(book, cancellationToken).ConfigureAwait(false);
            if (extracted is null)
            {
                return new DynamicImageResponse { HasImage = false };
            }

            return new DynamicImageResponse
            {
                HasImage = true,
                Stream = extracted.Value.Stream,
                Format = extracted.Value.Format
            };
        }
        catch (Exception e)
        {
            _logger.LogError(e, "failed to load cover from {Path}", item.Path);
            return new DynamicImageResponse { HasImage = false };
        }
    }

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
    {
        yield return ImageType.Primary;
    }

    /// <inheritdoc />
    public bool Supports(BaseItem item)
    {
        return item is Book;
    }
}
