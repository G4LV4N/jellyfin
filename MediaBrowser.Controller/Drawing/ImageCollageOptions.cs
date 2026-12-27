#nullable disable

using System.Collections.Generic;

#pragma warning disable CS1591

namespace MediaBrowser.Controller.Drawing
{
    public class ImageCollageOptions
    {
        /// <summary>
        /// Gets or sets the input paths.
        /// </summary>
        /// <value>The input paths.</value>
        public IReadOnlyList<string> InputPaths { get; set; }

        /// <summary>
        /// Gets or sets the output path.
        /// </summary>
        /// <value>The output path.</value>
        public string OutputPath { get; set; }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        /// <value>The width.</value>
        public int Width { get; set; }

        /// <summary>
        /// Gets or sets the height.
        /// </summary>
        /// <value>The height.</value>
        public int Height { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to use the smart Emby-style collage layout engine.
        /// </summary>
        public bool SmartLayout { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether tiles are separated by subtle dark borders.
        /// </summary>
        public bool Bordered { get; set; } = true;

        /// <summary>
        /// Gets or sets the maximum number of tiles to include in a smart collage (1 to 4).
        /// </summary>
        public int MaxTileCount { get; set; } = 4;

        /// <summary>
        /// Gets or sets a value indicating whether to render fallback title text when no usable artwork exists.
        /// </summary>
        public bool EnableFallbackOverlayText { get; set; }
    }
}
