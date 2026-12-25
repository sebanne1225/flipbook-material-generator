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
        private const int BaseFrameSize = 256;
        private const int Dxt5BytesPerPixel = 1;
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

        internal static long EstimateTextureBytes(
            OutputMode outputMode,
            int frameCount,
            int maxSheetSize,
            int framesPerPage)
        {
            if (frameCount <= 0 || maxSheetSize <= 0) return 0;

            var maxFrames = FlipbookSheetBuilder.CalculateMaxFrames(maxSheetSize);
            if (maxFrames <= 0) return 0;

            switch (outputMode)
            {
                case OutputMode.Texture2DArray:
                {
                    var effective = Mathf.Min(frameCount, maxFrames);
                    return (long)effective * BaseFrameSize * BaseFrameSize * Dxt5BytesPerPixel;
                }
                case OutputMode.LilToon:
                {
                    var effective = Mathf.Min(frameCount, maxFrames);
                    var (cols, rows) = FlipbookSheetBuilder.CalculateGrid(effective);
                    if (cols <= 0 || rows <= 0) return 0;

                    var frameSize = BaseFrameSize;
                    if (cols * frameSize > maxSheetSize || rows * frameSize > maxSheetSize)
                        frameSize = Mathf.Min(maxSheetSize / cols, maxSheetSize / rows);
                    return (long)(cols * frameSize) * (rows * frameSize) * Dxt5BytesPerPixel;
                }
                case OutputMode.MultiPageSequence:
                {
                    var fpp = framesPerPage > 0
                        ? framesPerPage
                        : FlipbookPageSplitter.CalculateFramesPerPage(maxSheetSize);
                    if (fpp <= 0) return 0;

                    var pageCount = Mathf.CeilToInt((float)frameCount / fpp);
                    var framesOnFullPage = Mathf.Min(frameCount, fpp);
                    var (cols, rows) = FlipbookSheetBuilder.CalculateGrid(framesOnFullPage);
                    if (cols <= 0 || rows <= 0) return 0;

                    var frameSize = BaseFrameSize;
                    if (cols * frameSize > maxSheetSize || rows * frameSize > maxSheetSize)
                        frameSize = Mathf.Min(maxSheetSize / cols, maxSheetSize / rows);
                    var perPage = (long)(cols * frameSize) * (rows * frameSize) * Dxt5BytesPerPixel;
                    return pageCount * perPage;
                }
                default:
                    return 0;
            }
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
