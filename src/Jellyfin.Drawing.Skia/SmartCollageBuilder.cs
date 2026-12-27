using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Jellyfin.Drawing.Skia;

/// <summary>
/// Builds polished, aspect-preserving Emby-style collage covers (0, 1, 2, 3, or 4 tiles)
/// without blurry upscaling past source resolution and with null-safe typeface handling.
/// </summary>
public sealed class SmartCollageBuilder
{
    private const int DefaultBorderGap = 4;
    private static readonly SKColor BackgroundColor = new(0x14, 0x14, 0x14);
    private static readonly SKColor TileMatteColor = new(0x1B, 0x1E, 0x24);
    private static readonly SKColor FallbackTopColor = new(0x23, 0x28, 0x33);
    private static readonly SKColor FallbackBottomColor = new(0x12, 0x14, 0x1A);
    private static readonly SKSamplingOptions HighQualitySampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly SkiaEncoder _skiaEncoder;

    /// <summary>
    /// Initializes a new instance of the <see cref="SmartCollageBuilder"/> class.
    /// </summary>
    /// <param name="skiaEncoder">The Skia encoder used to decode source images.</param>
    public SmartCollageBuilder(SkiaEncoder skiaEncoder)
    {
        _skiaEncoder = skiaEncoder;
    }

    /// <summary>
    /// Builds a smart collage image and encodes it to <paramref name="outputPath"/>.
    /// </summary>
    /// <param name="paths">Candidate image file paths.</param>
    /// <param name="outputPath">Destination file path.</param>
    /// <param name="width">Desired maximum width in pixels.</param>
    /// <param name="height">Desired maximum height in pixels.</param>
    /// <param name="bordered">Whether to render subtle dark borders between tiles.</param>
    /// <param name="maxTileCount">Maximum number of tiles (clamped 1..4).</param>
    /// <param name="fallbackTitle">Optional title drawn when no usable images exist.</param>
    /// <param name="enableFallbackOverlayText">Whether to draw <paramref name="fallbackTitle"/> when 0 images are available.</param>
    /// <param name="explicitTypeface">Optional typeface override (primarily for tests); defaults to <see cref="SkiaEncoder.DefaultTypeFace"/>.</param>
    /// <returns><c>true</c> if an output image was created; otherwise, <c>false</c>.</returns>
    public bool BuildSmartCollage(
        IReadOnlyList<string> paths,
        string outputPath,
        int width,
        int height,
        bool bordered = true,
        int maxTileCount = 4,
        string? fallbackTitle = null,
        bool enableFallbackOverlayText = true,
        SKTypeface? explicitTypeface = null)
    {
        ArgumentNullException.ThrowIfNull(outputPath);

        if (width <= 0 || height <= 0)
        {
            return false;
        }

        using var bitmap = BuildSmartCollageBitmap(
            paths,
            width,
            height,
            bordered,
            maxTileCount,
            fallbackTitle,
            enableFallbackOverlayText,
            explicitTypeface);

        if (bitmap is null)
        {
            return false;
        }

        var parentDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        using var outputStream = new SKFileWStream(outputPath);
        using var pixmap = new SKPixmap(bitmap.Info, bitmap.GetPixels());
        return pixmap.Encode(outputStream, StripCollageBuilder.GetEncodedFormat(outputPath), 92);
    }

    /// <summary>
    /// Builds the smart collage into an in-memory <see cref="SKBitmap"/>.
    /// </summary>
    /// <param name="paths">Candidate image file paths.</param>
    /// <param name="width">Desired maximum width in pixels.</param>
    /// <param name="height">Desired maximum height in pixels.</param>
    /// <param name="bordered">Whether to render subtle dark borders between tiles.</param>
    /// <param name="maxTileCount">Maximum number of tiles (clamped 1..4).</param>
    /// <param name="fallbackTitle">Optional title drawn when no usable images exist.</param>
    /// <param name="enableFallbackOverlayText">Whether to draw <paramref name="fallbackTitle"/> when 0 images are available.</param>
    /// <param name="explicitTypeface">Optional typeface override (primarily for tests).</param>
    /// <returns>The rendered bitmap, or <c>null</c> if nothing should be generated.</returns>
    public SKBitmap? BuildSmartCollageBitmap(
        IReadOnlyList<string> paths,
        int width,
        int height,
        bool bordered = true,
        int maxTileCount = 4,
        string? fallbackTitle = null,
        bool enableFallbackOverlayText = true,
        SKTypeface? explicitTypeface = null)
    {
        var clampedMax = Math.Clamp(maxTileCount, 1, 4);
        var loaded = new List<SKBitmap>(clampedMax);
        try
        {
            if (paths is not null && paths.Count > 0)
            {
                var nextIndex = 0;
                while (loaded.Count < clampedMax && nextIndex < paths.Count)
                {
                    var img = SkiaHelper.GetNextValidImage(_skiaEncoder, paths, nextIndex, out var updatedIndex);
                    nextIndex = updatedIndex;
                    if (img is null)
                    {
                        break;
                    }

                    if (img.Width > 0 && img.Height > 0)
                    {
                        loaded.Add(img);
                    }
                    else
                    {
                        img.Dispose();
                    }
                }
            }

            if (loaded.Count == 0)
            {
                return enableFallbackOverlayText
                    ? BuildFallbackBitmap(width, height, fallbackTitle, explicitTypeface ?? SkiaEncoder.DefaultTypeFace)
                    : null;
            }

            var gap = bordered && loaded.Count > 1 ? DefaultBorderGap : 0;
            var outerMargin = bordered && loaded.Count > 1 ? DefaultBorderGap : 0;
            var baseSlots = ComputeLayout(loaded.Count, width, height, outerMargin, gap);

            // Prevent blurry upscaling past source resolution across the whole canvas
            var maxCanvasScale = 1f;
            var requiredScale = 0f;
            for (var i = 0; i < loaded.Count; i++)
            {
                var src = loaded[i];
                var slot = baseSlots[i];
                var crop = ComputeCenterCropRect(src.Width, src.Height, slot.Width, slot.Height);
                var fitScale = Math.Min(crop.Width / slot.Width, crop.Height / slot.Height);
                if (fitScale > requiredScale)
                {
                    requiredScale = fitScale;
                }
            }

            if (requiredScale > 0f && requiredScale < 1f)
            {
                maxCanvasScale = requiredScale;
            }

            var outWidth = Math.Max(1, (int)Math.Round(width * maxCanvasScale));
            var outHeight = Math.Max(1, (int)Math.Round(height * maxCanvasScale));
            var scaledGap = bordered && loaded.Count > 1 ? Math.Max(1, (int)Math.Round(DefaultBorderGap * maxCanvasScale)) : 0;
            var scaledMargin = bordered && loaded.Count > 1 ? scaledGap : 0;
            var slots = ComputeLayout(loaded.Count, outWidth, outHeight, scaledMargin, scaledGap);

            var bitmap = new SKBitmap(outWidth, outHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(BackgroundColor);

            using var paint = new SKPaint { IsAntialias = true };
            using var mattePaint = new SKPaint { Color = TileMatteColor, Style = SKPaintStyle.Fill };

            for (var i = 0; i < loaded.Count; i++)
            {
                var src = loaded[i];
                var slot = slots[i];
                if (slot.Width <= 0 || slot.Height <= 0)
                {
                    continue;
                }

                DrawTileWithoutUpscaling(canvas, src, slot, paint, mattePaint);
            }

            return bitmap;
        }
        finally
        {
            foreach (var bmp in loaded)
            {
                bmp.Dispose();
            }
        }
    }

    /// <summary>
    /// Computes the aspect-ratio-preserving center-crop rectangle in source pixels.
    /// </summary>
    /// <param name="srcWidth">Source image width.</param>
    /// <param name="srcHeight">Source image height.</param>
    /// <param name="dstWidth">Destination tile width.</param>
    /// <param name="dstHeight">Destination tile height.</param>
    /// <returns>The source crop rectangle.</returns>
    public static SKRect ComputeCenterCropRect(int srcWidth, int srcHeight, float dstWidth, float dstHeight)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0)
        {
            return SKRect.Create(0, 0, Math.Max(0, srcWidth), Math.Max(0, srcHeight));
        }

        var srcAspect = (float)srcWidth / srcHeight;
        var dstAspect = dstWidth / dstHeight;

        if (srcAspect > dstAspect)
        {
            var cropWidth = srcHeight * dstAspect;
            var left = (srcWidth - cropWidth) / 2f;
            return SKRect.Create(left, 0, cropWidth, srcHeight);
        }
        else
        {
            var cropHeight = srcWidth / dstAspect;
            var top = (srcHeight - cropHeight) / 2f;
            return SKRect.Create(0, top, srcWidth, cropHeight);
        }
    }

    private static SKRect[] ComputeLayout(int count, int width, int height, int margin, int gap)
    {
        var innerW = Math.Max(1f, width - (margin * 2f));
        var innerH = Math.Max(1f, height - (margin * 2f));
        var isPortrait = height > width;

        switch (count)
        {
            case 1:
                return [SKRect.Create(0, 0, width, height)];

            case 2:
                if (isPortrait)
                {
                    var h = Math.Max(1f, (innerH - gap) / 2f);
                    return
                    [
                        SKRect.Create(margin, margin, innerW, h),
                        SKRect.Create(margin, margin + h + gap, innerW, h)
                    ];
                }
                else
                {
                    var w = Math.Max(1f, (innerW - gap) / 2f);
                    return
                    [
                        SKRect.Create(margin, margin, w, innerH),
                        SKRect.Create(margin + w + gap, margin, w, innerH)
                    ];
                }

            case 3:
                if (isPortrait)
                {
                    var topH = Math.Max(1f, (innerH - gap) * 0.54f);
                    var botH = Math.Max(1f, innerH - gap - topH);
                    var halfW = Math.Max(1f, (innerW - gap) / 2f);
                    return
                    [
                        SKRect.Create(margin, margin, innerW, topH),
                        SKRect.Create(margin, margin + topH + gap, halfW, botH),
                        SKRect.Create(margin + halfW + gap, margin + topH + gap, halfW, botH)
                    ];
                }
                else
                {
                    var leftW = Math.Max(1f, (innerW - gap) * 0.5f);
                    var rightW = Math.Max(1f, innerW - gap - leftW);
                    var halfH = Math.Max(1f, (innerH - gap) / 2f);
                    return
                    [
                        SKRect.Create(margin, margin, leftW, innerH),
                        SKRect.Create(margin + leftW + gap, margin, rightW, halfH),
                        SKRect.Create(margin + leftW + gap, margin + halfH + gap, rightW, halfH)
                    ];
                }

            default:
                {
                    var cellW = Math.Max(1f, (innerW - gap) / 2f);
                    var cellH = Math.Max(1f, (innerH - gap) / 2f);
                    return
                    [
                        SKRect.Create(margin, margin, cellW, cellH),
                        SKRect.Create(margin + cellW + gap, margin, cellW, cellH),
                        SKRect.Create(margin, margin + cellH + gap, cellW, cellH),
                        SKRect.Create(margin + cellW + gap, margin + cellH + gap, cellW, cellH)
                    ];
                }
        }
    }

    private static void DrawTileWithoutUpscaling(SKCanvas canvas, SKBitmap source, SKRect slot, SKPaint paint, SKPaint mattePaint)
    {
        var crop = ComputeCenterCropRect(source.Width, source.Height, slot.Width, slot.Height);
        var needsUpscale = crop.Width < slot.Width - 0.5f || crop.Height < slot.Height - 0.5f;

        canvas.Save();
        canvas.ClipRect(slot);

        using var image = SKImage.FromBitmap(source);
        if (!needsUpscale)
        {
            // Source is at least as large as the destination slot: full center-cropped fill
            canvas.DrawImage(image, crop, slot, HighQualitySampling, paint);
        }
        else
        {
            // Tiny tile inside a larger mixed-resolution collage: avoid blurry upscaling
            canvas.DrawRect(slot, mattePaint);
            var drawW = Math.Min(slot.Width, source.Width);
            var drawH = Math.Min(slot.Height, source.Height);
            var target = SKRect.Create(
                slot.Left + ((slot.Width - drawW) / 2f),
                slot.Top + ((slot.Height - drawH) / 2f),
                drawW,
                drawH);
            var innerCrop = ComputeCenterCropRect(source.Width, source.Height, drawW, drawH);
            canvas.DrawImage(image, innerCrop, target, HighQualitySampling, paint);
        }

        canvas.Restore();
    }

    private static SKBitmap BuildFallbackBitmap(int width, int height, string? title, SKTypeface? typeface)
    {
        var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(width, height),
            [FallbackTopColor, FallbackBottomColor],
            SKShaderTileMode.Clamp);
        using var bgPaint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, width, height, bgPaint);

        // Guard against null typeface so fallback generation can never throw or enter a retry loop
        if (string.IsNullOrWhiteSpace(title) || typeface is null)
        {
            return bitmap;
        }

        var fontSize = Math.Clamp(Math.Min(width, height) * 0.14f, 18f, 64f);
        using var font = new SKFont(typeface, fontSize);
        using var textPaint = new SKPaint
        {
            Color = SKColors.White.WithAlpha(0xEE),
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };

        var maxTextWidth = width * 0.82f;
        var lines = WrapText(title.Trim(), font, maxTextWidth, maxLines: 3);
        var lineHeight = font.Size * 1.25f;
        var totalHeight = lines.Count * lineHeight;
        var startY = ((height - totalHeight) / 2f) + font.Size;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var lineWidth = font.MeasureText(line);
            var x = (width - lineWidth) / 2f;
            var y = startY + (i * lineHeight);
            canvas.DrawText(line, x, y, SKTextAlign.Left, font, textPaint);
        }

        return bitmap;
    }

    private static List<string> WrapText(string text, SKFont font, float maxWidth, int maxLines)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>(maxLines);
        var current = string.Empty;

        foreach (var word in words)
        {
            var candidate = string.IsNullOrEmpty(current) ? word : current + " " + word;
            if (font.MeasureText(candidate) <= maxWidth || string.IsNullOrEmpty(current))
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                if (lines.Count == maxLines - 1)
                {
                    current = word;
                    break;
                }

                current = word;
            }
        }

        if (!string.IsNullOrEmpty(current))
        {
            var remainingIndex = text.IndexOf(current, StringComparison.Ordinal);
            var finalLine = lines.Count == maxLines - 1 && remainingIndex >= 0
                ? text[remainingIndex..]
                : current;

            if (font.MeasureText(finalLine) > maxWidth && finalLine.Length > 3)
            {
                while (finalLine.Length > 1 && font.MeasureText(finalLine + "…") > maxWidth)
                {
                    finalLine = finalLine[..^1];
                }

                finalLine += "…";
            }

            lines.Add(finalLine);
        }

        return lines;
    }
}
