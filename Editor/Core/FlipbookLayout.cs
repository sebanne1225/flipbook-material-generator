using System;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal enum AspectRatioMode
    {
        KeepAspect,
        Square,
    }

    internal enum FrameResolutionMode
    {
        Standard,
        Size256,
        Size512,
    }

    internal enum CompressionPreference
    {
        SizePriority,
        QualityPriority,
    }

    internal readonly struct SheetLayout
    {
        internal int Columns { get; }
        internal int Rows { get; }
        internal int CellWidth { get; }
        internal int CellHeight { get; }

        internal int SheetWidth => Columns * CellWidth;
        internal int SheetHeight => Rows * CellHeight;
        internal int SlotCapacity => Columns * Rows;

        internal SheetLayout(int columns, int rows, int cellWidth, int cellHeight)
        {
            Columns = columns;
            Rows = rows;
            CellWidth = cellWidth;
            CellHeight = cellHeight;
        }
    }

    internal readonly struct ArrayLayout
    {
        internal int CellWidth { get; }
        internal int CellHeight { get; }

        internal ArrayLayout(int cellWidth, int cellHeight)
        {
            CellWidth = cellWidth;
            CellHeight = cellHeight;
        }
    }

    internal readonly struct FrameLimitCheckResult
    {
        internal bool IsAllowed { get; }
        internal int EffectiveFrameCount { get; }
        internal int MaxFrames { get; }
        internal bool TrimmedSingleFrame { get; }
        internal string Reason { get; }

        internal FrameLimitCheckResult(
            bool isAllowed,
            int effectiveFrameCount,
            int maxFrames,
            bool trimmedSingleFrame,
            string reason)
        {
            IsAllowed = isAllowed;
            EffectiveFrameCount = effectiveFrameCount;
            MaxFrames = maxFrames;
            TrimmedSingleFrame = trimmedSingleFrame;
            Reason = reason;
        }
    }

    internal static class FlipbookLayout
    {
        internal const int DefaultSheetCellSize = 256;
        internal const int DefaultArrayCellSize = 512;
        internal const int HighCellSize = 512;
        internal const int MaxArrayFrames = 256;

        internal static bool IsPowerOfTwo(int value)
        {
            return value > 0 && (value & (value - 1)) == 0;
        }

        internal static int ResolveTargetCellLongSide(OutputMode outputMode, FrameResolutionMode resolutionMode)
        {
            switch (resolutionMode)
            {
                case FrameResolutionMode.Size256:
                    return DefaultSheetCellSize;
                case FrameResolutionMode.Size512:
                    return HighCellSize;
                default:
                    return outputMode == OutputMode.Texture2DArray
                        ? DefaultArrayCellSize
                        : DefaultSheetCellSize;
            }
        }

        internal static int ResolveEffectiveExtractResolution(
            int configuredExtractMaxRes,
            OutputMode outputMode,
            FrameResolutionMode resolutionMode)
        {
            var required = ResolveTargetCellLongSide(outputMode, resolutionMode);
            return Math.Max(configuredExtractMaxRes, required);
        }

        internal static int HighestPowerOfTwoAtMost(int value)
        {
            if (value <= 0) return 0;
            var p = 1;
            while (p <= value / 2)
                p <<= 1;
            return p;
        }

        internal static int NearestPowerOfTwo(double value, int minPow2 = 4, int maxPow2 = 4096)
        {
            if (value <= minPow2) return minPow2;
            if (value >= maxPow2) return maxPow2;

            var exp = (int)Math.Round(Math.Log(value, 2.0), MidpointRounding.AwayFromZero);
            var candidate = 1 << Math.Max(0, exp);
            if (candidate < minPow2) return minPow2;
            if (candidate > maxPow2) return maxPow2;
            return candidate;
        }

        internal static int RoundToMultipleOf4(double value, int min = 4, int max = 4096)
        {
            if (value <= min) return min;
            if (value >= max) return max;

            var rounded = (int)Math.Round(value / 4.0, MidpointRounding.AwayFromZero) * 4;
            if (rounded < min) return min;
            if (rounded > max) return max;
            return rounded;
        }

        internal static (int cellWidth, int cellHeight) CalculateSheetCellSize(
            int sourceWidth,
            int sourceHeight,
            int targetLongSide = DefaultSheetCellSize,
            bool keepAspectRatio = true,
            int maxSheetSize = 4096)
        {
            var clampedMax = Math.Max(4, HighestPowerOfTwoAtMost(Math.Max(4, maxSheetSize)));
            var longSide = NearestPowerOfTwo(targetLongSide, 4, clampedMax);

            if (!keepAspectRatio || sourceWidth <= 0 || sourceHeight <= 0)
                return (longSide, longSide);

            if (sourceWidth >= sourceHeight)
            {
                var idealHeight = longSide * ((double)sourceHeight / sourceWidth);
                var cellHeight = NearestPowerOfTwo(idealHeight, 4, longSide);
                return (longSide, cellHeight);
            }
            else
            {
                var idealWidth = longSide * ((double)sourceWidth / sourceHeight);
                var cellWidth = NearestPowerOfTwo(idealWidth, 4, longSide);
                return (cellWidth, longSide);
            }
        }

        internal static ArrayLayout CalculateArrayLayout(
            int sourceWidth,
            int sourceHeight,
            int targetLongSide = DefaultArrayCellSize,
            bool keepAspectRatio = true)
        {
            var longSide = RoundToMultipleOf4(targetLongSide, 4, 4096);

            if (!keepAspectRatio || sourceWidth <= 0 || sourceHeight <= 0)
                return new ArrayLayout(longSide, longSide);

            if (sourceWidth >= sourceHeight)
            {
                var cellHeight = RoundToMultipleOf4(longSide * ((double)sourceHeight / sourceWidth), 4, longSide);
                return new ArrayLayout(longSide, cellHeight);
            }
            else
            {
                var cellWidth = RoundToMultipleOf4(longSide * ((double)sourceWidth / sourceHeight), 4, longSide);
                return new ArrayLayout(cellWidth, longSide);
            }
        }

        /// <summary>
        /// Single source of truth for how many frames fit on one sprite sheet page.
        /// Both columns and rows are powers of two so the resulting sheet stays POT and DXT/BC7 compressible.
        /// </summary>
        internal static int CalculateFramesPerPage(
            int maxSheetSize,
            int cellWidth = DefaultSheetCellSize,
            int cellHeight = DefaultSheetCellSize)
        {
            if (maxSheetSize <= 0 || cellWidth <= 0 || cellHeight <= 0) return 0;

            var maxCols = HighestPowerOfTwoAtMost(maxSheetSize / cellWidth);
            var maxRows = HighestPowerOfTwoAtMost(maxSheetSize / cellHeight);
            return maxCols * maxRows;
        }

        internal static int CalculateMaxFrames(
            OutputMode outputMode,
            int maxSheetSize,
            int cellWidth = DefaultSheetCellSize,
            int cellHeight = DefaultSheetCellSize)
        {
            switch (outputMode)
            {
                case OutputMode.Texture2DArray:
                    return MaxArrayFrames;
                case OutputMode.LilToon:
                    return CalculateFramesPerPage(maxSheetSize, cellWidth, cellHeight);
                case OutputMode.MultiPageSequence:
                    return int.MaxValue;
                default:
                    return 0;
            }
        }

        internal static FrameLimitCheckResult EvaluateFrameLimit(
            OutputMode outputMode,
            int frameCount,
            int maxFrames,
            bool allowSingleFrameTrim)
        {
            if (outputMode == OutputMode.MultiPageSequence)
            {
                return new FrameLimitCheckResult(true, frameCount, int.MaxValue, false, null);
            }

            if (frameCount <= maxFrames)
            {
                return new FrameLimitCheckResult(true, frameCount, maxFrames, false, null);
            }

            if (allowSingleFrameTrim && frameCount == maxFrames + 1)
            {
                var note =
                    $"動画の端数によりフレーム数が上限 ({maxFrames}) を 1 枚超えたため（{frameCount} 枚）、最後の 1 枚を除外して {maxFrames} 枚で生成します。";
                return new FrameLimitCheckResult(true, maxFrames, maxFrames, true, note);
            }

            var modeLabel = outputMode == OutputMode.Texture2DArray
                ? $"Texture2DArray の上限（{maxFrames} フレーム）"
                : $"最大シートサイズの収容上限（{maxFrames} フレーム）";
            var reason =
                $"フレーム数（{frameCount}）が {modeLabel} を超えているため生成を中止しました。\n" +
                "FPS を下げる、トリミングで短くする、または MultiPageSequence モードを使用してください。";
            return new FrameLimitCheckResult(false, 0, maxFrames, false, reason);
        }

        internal static SheetLayout CalculateSheetLayout(
            int frameCount,
            int maxSheetSize,
            int cellWidth = DefaultSheetCellSize,
            int cellHeight = DefaultSheetCellSize)
        {
            if (frameCount <= 0 || maxSheetSize <= 0 || cellWidth <= 0 || cellHeight <= 0)
                return default;

            var sheetCap = HighestPowerOfTwoAtMost(maxSheetSize);
            if (sheetCap < 4) return default;

            var cw = NearestPowerOfTwo(cellWidth, 4, sheetCap);
            var ch = NearestPowerOfTwo(cellHeight, 4, sheetCap);

            while (CalculateFramesPerPage(sheetCap, cw, ch) < frameCount && (cw > 4 || ch > 4))
            {
                if (cw > 4 && ch > 4)
                {
                    cw /= 2;
                    ch /= 2;
                }
                else if (cw > 4)
                {
                    cw /= 2;
                }
                else
                {
                    ch /= 2;
                }
            }

            var maxCols = HighestPowerOfTwoAtMost(sheetCap / cw);
            var maxRows = HighestPowerOfTwoAtMost(sheetCap / ch);
            if (maxCols <= 0 || maxRows <= 0) return default;

            var bestCols = maxCols;
            var bestRows = maxRows;
            var found = false;
            var bestArea = long.MaxValue;
            var bestMaxDim = int.MaxValue;
            var bestPortraitPenalty = int.MaxValue;

            for (var c = 1; c <= maxCols; c <<= 1)
            {
                for (var r = 1; r <= maxRows; r <<= 1)
                {
                    if ((long)c * r < frameCount) continue;

                    var sheetW = c * cw;
                    var sheetH = r * ch;
                    var area = (long)sheetW * sheetH;
                    var maxDim = Math.Max(sheetW, sheetH);
                    var portraitPenalty = sheetW < sheetH ? 1 : 0;

                    if (!found
                        || area < bestArea
                        || (area == bestArea && maxDim < bestMaxDim)
                        || (area == bestArea && maxDim == bestMaxDim && portraitPenalty < bestPortraitPenalty))
                    {
                        found = true;
                        bestArea = area;
                        bestMaxDim = maxDim;
                        bestPortraitPenalty = portraitPenalty;
                        bestCols = c;
                        bestRows = r;
                    }
                }
            }

            return new SheetLayout(bestCols, bestRows, cw, ch);
        }

        internal static (int columns, int rows) CalculatePowerOfTwoGrid(
            int frameCount,
            int cellWidth = DefaultSheetCellSize,
            int cellHeight = DefaultSheetCellSize,
            int maxSheetSize = 4096)
        {
            var layout = CalculateSheetLayout(frameCount, maxSheetSize, cellWidth, cellHeight);
            return (layout.Columns, layout.Rows);
        }

        internal static Vector3 CalculateQuadScale(
            int sourceWidth,
            int sourceHeight,
            bool keepAspectRatio = true)
        {
            if (!keepAspectRatio || sourceWidth <= 0 || sourceHeight <= 0)
                return Vector3.one;

            if (sourceWidth >= sourceHeight)
                return new Vector3(1f, (float)sourceHeight / sourceWidth, 1f);

            return new Vector3((float)sourceWidth / sourceHeight, 1f, 1f);
        }
    }
}
