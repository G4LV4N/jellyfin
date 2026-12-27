using System.Collections.Generic;
using System.Linq;
using Emby.Server.Implementations.Images;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;

namespace Emby.Server.Implementations.Collections
{
    /// <summary>
    /// A collection image provider that generates Emby-style collage covers from collection contents.
    /// Implements <see cref="IPreRefreshProvider"/> so UI-created collections (which default to
    /// <c>IsLocked = true</c> / <c>&lt;LockData&gt;true&lt;/LockData&gt;</c>) still receive dynamic covers.
    /// </summary>
    public class CollectionImageProvider : BaseDynamicImageProvider<BoxSet>, IPreRefreshProvider
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="CollectionImageProvider"/> class.
        /// </summary>
        /// <param name="fileSystem">The filesystem.</param>
        /// <param name="providerManager">The provider manager.</param>
        /// <param name="applicationPaths">The application paths.</param>
        /// <param name="imageProcessor">The image processor.</param>
        /// <param name="configurationManager">Optional server configuration manager for reading <c>dynamiccovers.xml</c>.</param>
        public CollectionImageProvider(
            IFileSystem fileSystem,
            IProviderManager providerManager,
            IApplicationPaths applicationPaths,
            IImageProcessor imageProcessor,
            IServerConfigurationManager? configurationManager = null)
            : base(fileSystem, providerManager, applicationPaths, imageProcessor, configurationManager)
        {
        }

        /// <inheritdoc />
        protected override bool Supports(BaseItem item)
        {
            if (!GetDynamicCoverOptions().EnableAutoCovers)
            {
                return false;
            }

            return base.Supports(item);
        }

        /// <inheritdoc />
        protected override IReadOnlyList<BaseItem> GetItemsWithImages(BaseItem item)
        {
            var boxSet = (BoxSet)item;

            return boxSet.Children.Concat(boxSet.GetLinkedChildren())
                .Select(i =>
                {
                    var subItem = i;

                    if (subItem is Episode episode)
                    {
                        var series = episode.Series;
                        if (series is not null && series.HasImage(ImageType.Primary))
                        {
                            return series;
                        }
                    }

                    if (subItem.HasImage(ImageType.Primary))
                    {
                        return subItem;
                    }

                    var parent = subItem.GetOwner() ?? subItem.GetParent();

                    if (parent is MusicAlbum && parent.HasImage(ImageType.Primary))
                    {
                        return parent;
                    }

                    return null;
                })
                .Where(i => i is not null)
                .GroupBy(x => x!.Id)
                .Select(x => x.First())
                .ToList()!;
        }

        /// <inheritdoc />
        protected override string CreateImage(BaseItem item, IReadOnlyCollection<BaseItem> itemsWithImages, string outputPathWithoutExtension, ImageType imageType, int imageIndex)
        {
            return CreateSmartCollageForItem(item, itemsWithImages.ToList(), outputPathWithoutExtension, imageType);
        }
    }
}
