using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal static class FlipbookGeneratorUtility
    {
        internal const float MinFps = 0.1f;

        private static readonly Regex SlotPattern = new Regex(@"^(\d{2})_.+$", RegexOptions.Compiled);
        private static readonly HashSet<char> InvalidNameChars = BuildInvalidNameChars();

        private static HashSet<char> BuildInvalidNameChars()
        {
            var set = new HashSet<char>(Path.GetInvalidFileNameChars());
            set.Add('/');
            set.Add('\\');
            set.Add(':');
            set.Add('*');
            set.Add('?');
            set.Add('"');
            set.Add('<');
            set.Add('>');
            set.Add('|');
            return set;
        }

        internal static float ClampFps(float fps)
        {
            return fps < MinFps ? MinFps : fps;
        }

        internal static float CalculateFps(int frameCount, int minutes, float seconds)
        {
            var totalDuration = minutes * 60f + seconds;
            if (totalDuration <= 0f) return 0f;
            return frameCount / totalDuration;
        }

        internal static int EstimateFrameCount(float durationSeconds, float fps)
        {
            if (durationSeconds <= 0f || fps <= 0f) return 0;
            return Mathf.RoundToInt(durationSeconds * fps);
        }

        internal static bool IsBlockCompressed4x4(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.DXT1Crunched:
                case TextureFormat.DXT5:
                case TextureFormat.DXT5Crunched:
                case TextureFormat.BC4:
                case TextureFormat.BC5:
                case TextureFormat.BC6H:
                case TextureFormat.BC7:
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC2_RGB:
                case TextureFormat.ETC2_RGBA8:
                case TextureFormat.ASTC_4x4:
                    return true;
                default:
                    return false;
            }
        }

        internal static int GetBitsPerPixel(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.DXT1Crunched:
                case TextureFormat.BC4:
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC2_RGB:
                case TextureFormat.PVRTC_RGB4:
                case TextureFormat.PVRTC_RGBA4:
                    return 4;
                case TextureFormat.DXT5:
                case TextureFormat.DXT5Crunched:
                case TextureFormat.BC5:
                case TextureFormat.BC6H:
                case TextureFormat.BC7:
                case TextureFormat.ETC2_RGBA8:
                case TextureFormat.ASTC_4x4:
                case TextureFormat.Alpha8:
                case TextureFormat.R8:
                    return 8;
                case TextureFormat.RGB565:
                case TextureFormat.RGBA4444:
                case TextureFormat.R16:
                case TextureFormat.RG16:
                    return 16;
                case TextureFormat.RGB24:
                    return 24;
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                    return 32;
                case TextureFormat.RGBAHalf:
                    return 64;
                case TextureFormat.RGBAFloat:
                    return 128;
                default:
                    return 32;
            }
        }

        internal static long CalculateTextureBytes(
            int width,
            int height,
            int sliceCount,
            TextureFormat format,
            bool hasMipmaps)
        {
            if (width <= 0 || height <= 0 || sliceCount <= 0) return 0;

            var bpp = GetBitsPerPixel(format);
            var block4x4 = IsBlockCompressed4x4(format);
            long singleSliceBytes = 0;

            var w = width;
            var h = height;
            while (true)
            {
                if (block4x4)
                {
                    var blocksX = (w + 3) / 4;
                    var blocksY = (h + 3) / 4;
                    var blockBytes = bpp * 2; // 16 pixels * bpp / 8 = bpp * 2
                    singleSliceBytes += (long)blocksX * blocksY * blockBytes;
                }
                else
                {
                    singleSliceBytes += ((long)w * h * bpp + 7) / 8;
                }

                if (!hasMipmaps || (w == 1 && h == 1))
                    break;

                w = Math.Max(1, w >> 1);
                h = Math.Max(1, h >> 1);
            }

            return singleSliceBytes * sliceCount;
        }

        internal static long CalculateActualTextureBytes(Texture texture)
        {
            if (texture == null) return 0;

            if (texture is Texture2D tex2D)
            {
                return CalculateTextureBytes(
                    tex2D.width, tex2D.height, 1, tex2D.format, tex2D.mipmapCount > 1);
            }

            if (texture is Texture2DArray texArray)
            {
                return CalculateTextureBytes(
                    texArray.width, texArray.height, texArray.depth, texArray.format, texArray.mipmapCount > 1);
            }

            return 0;
        }

        internal static string FormatTextureFormatLabel(TextureFormat format, bool isUncompressedFallback = false)
        {
            switch (format)
            {
                case TextureFormat.DXT1:
                    return "PC/DXT1";
                case TextureFormat.BC7:
                    return "PC/BC7";
                case TextureFormat.DXT5:
                    return "PC/DXT5";
                case TextureFormat.RGBA32:
                    return isUncompressedFallback ? "RGBA32・非PCビルド先のため無圧縮" : "RGBA32";
                default:
                    return format.ToString();
            }
        }

        internal static long EstimateTextureBytes(
            OutputMode outputMode,
            int frameCount,
            int maxSheetSize,
            int framesPerPage,
            int cellWidth,
            int cellHeight,
            TextureFormat format)
        {
            if (frameCount <= 0 || maxSheetSize <= 0 || cellWidth <= 0 || cellHeight <= 0) return 0;

            switch (outputMode)
            {
                case OutputMode.Texture2DArray:
                {
                    var effective = Mathf.Min(frameCount, FlipbookLayout.MaxArrayFrames);
                    var w = FlipbookLayout.RoundToMultipleOf4(cellWidth, 4, 4096);
                    var h = FlipbookLayout.RoundToMultipleOf4(cellHeight, 4, 4096);
                    return CalculateTextureBytes(w, h, effective, format, hasMipmaps: false);
                }
                case OutputMode.LilToon:
                {
                    var maxFrames = FlipbookLayout.CalculateFramesPerPage(maxSheetSize, cellWidth, cellHeight);
                    if (maxFrames <= 0) return 0;
                    var effective = Mathf.Min(frameCount, maxFrames);
                    var layout = FlipbookLayout.CalculateSheetLayout(effective, maxSheetSize, cellWidth, cellHeight);
                    if (layout.Columns <= 0 || layout.Rows <= 0) return 0;
                    return CalculateTextureBytes(layout.SheetWidth, layout.SheetHeight, 1, format, hasMipmaps: true);
                }
                case OutputMode.MultiPageSequence:
                {
                    var fpp = framesPerPage > 0
                        ? framesPerPage
                        : FlipbookLayout.CalculateFramesPerPage(maxSheetSize, cellWidth, cellHeight);
                    if (fpp <= 0) return 0;

                    long total = 0;
                    for (var offset = 0; offset < frameCount; offset += fpp)
                    {
                        var pageFrames = Math.Min(fpp, frameCount - offset);
                        var layout = FlipbookLayout.CalculateSheetLayout(pageFrames, maxSheetSize, cellWidth, cellHeight);
                        if (layout.Columns <= 0 || layout.Rows <= 0) return 0;
                        total += CalculateTextureBytes(layout.SheetWidth, layout.SheetHeight, 1, format, hasMipmaps: true);
                    }
                    return total;
                }
                default:
                    return 0;
            }
        }

        internal static long EstimateTextureBytes(
            OutputMode outputMode,
            int frameCount,
            int maxSheetSize,
            int framesPerPage)
        {
            var defaultCell = outputMode == OutputMode.Texture2DArray
                ? FlipbookLayout.DefaultArrayCellSize
                : FlipbookLayout.DefaultSheetCellSize;
            return EstimateTextureBytes(
                outputMode, frameCount, maxSheetSize, framesPerPage,
                defaultCell, defaultCell, TextureFormat.DXT1);
        }

        internal static string SanitizeSlotName(string rawName, string fallback = "Flipbook")
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return fallback;

            var trimmed = rawName.Trim();
            var sb = new StringBuilder(trimmed.Length);
            var prevWasUnderscore = false;

            foreach (var ch in trimmed)
            {
                if (InvalidNameChars.Contains(ch) || char.IsControl(ch))
                {
                    if (!prevWasUnderscore)
                    {
                        sb.Append('_');
                        prevWasUnderscore = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    prevWasUnderscore = false;
                }
            }

            var sanitized = sb.ToString().Trim(' ', '.', '_');
            return string.IsNullOrEmpty(sanitized) ? fallback : sanitized;
        }

        internal static bool TryParseSlotNumber(string folderName, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(folderName)) return false;
            var match = SlotPattern.Match(folderName);
            if (!match.Success) return false;
            return int.TryParse(match.Groups[1].Value, out number);
        }

        internal static string BuildSplitPreview(int totalFrames, int framesPerPage)
        {
            if (totalFrames <= 0 || framesPerPage <= 0) return "0 ページ ()";
            var pageCount = Mathf.CeilToInt((float)totalFrames / framesPerPage);
            var frameCounts = new int[pageCount];
            for (var i = 0; i < pageCount; i++)
                frameCounts[i] = Mathf.Min(framesPerPage, totalFrames - i * framesPerPage);
            return $"{pageCount} ページ ({CompressSplitPreview(frameCounts)})";
        }

        internal static string CompressSplitPreview(int[] frameCounts)
        {
            if (frameCounts == null || frameCounts.Length == 0) return string.Empty;
            var parts = new List<string>();
            var i = 0;
            while (i < frameCounts.Length)
            {
                var val = frameCounts[i];
                var run = 1;
                while (i + run < frameCounts.Length && frameCounts[i + run] == val) run++;
                parts.Add(run > 1 ? $"{val}f\u00d7{run}" : $"{val}f");
                i += run;
            }
            return string.Join(" + ", parts);
        }
    }
}
