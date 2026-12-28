using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal sealed class FlipbookSheetResult
    {
        internal int Columns { get; }
        internal int Rows { get; }
        internal int TotalFrames { get; }
        internal int CellWidth { get; }
        internal int CellHeight { get; }
        internal int SheetWidth => Columns * CellWidth;
        internal int SheetHeight => Rows * CellHeight;
        internal int TextureSize => Math.Max(CellWidth, CellHeight);
        internal bool HasAlpha { get; }
        internal TextureFormat ActualFormat { get; }
        internal string SavedPath { get; }

        internal FlipbookSheetResult(
            int columns,
            int rows,
            int totalFrames,
            int cellWidth,
            int cellHeight,
            bool hasAlpha,
            TextureFormat actualFormat,
            string savedPath)
        {
            Columns = columns;
            Rows = rows;
            TotalFrames = totalFrames;
            CellWidth = cellWidth;
            CellHeight = cellHeight;
            HasAlpha = hasAlpha;
            ActualFormat = actualFormat;
            SavedPath = savedPath;
        }
    }

    internal static class FlipbookSheetBuilder
    {
        internal static FlipbookSheetResult Build(
            Texture2D[] frames,
            string outputPath,
            int maxSheetSize,
            int cellWidth = FlipbookLayout.DefaultSheetCellSize,
            int cellHeight = FlipbookLayout.DefaultSheetCellSize,
            bool? hasAlphaOverride = null,
            CompressionPreference compressionPreference = CompressionPreference.SizePriority)
        {
            if (frames == null || frames.Length == 0)
            {
                FlipbookGeneratorLog.Error("No frames provided to FlipbookSheetBuilder.");
                return null;
            }

            var layout = FlipbookLayout.CalculateSheetLayout(
                frames.Length, maxSheetSize, cellWidth, cellHeight);
            var columns = layout.Columns;
            var rows = layout.Rows;
            var finalCellW = layout.CellWidth;
            var finalCellH = layout.CellHeight;
            var sheetWidth = layout.SheetWidth;
            var sheetHeight = layout.SheetHeight;

            if (finalCellW < cellWidth || finalCellH < cellHeight)
            {
                FlipbookGeneratorLog.Warn(
                    $"Frame size reduced to {finalCellW}x{finalCellH}px to fit within {maxSheetSize}x{maxSheetSize}.");
            }

            var hasAlpha = hasAlphaOverride ?? FlipbookFileUtility.HasTransparency(frames);

            var sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGBA32, false, false);
            var clearPixels = new Color32[sheetWidth * sheetHeight];
            if (!hasAlpha)
            {
                var opaqueBlack = new Color32(0, 0, 0, 255);
                for (var p = 0; p < clearPixels.Length; p++)
                    clearPixels[p] = opaqueBlack;
            }
            sheet.SetPixels32(clearPixels);

            for (var i = 0; i < frames.Length; i++)
            {
                var col = i % columns;
                var row = rows - 1 - i / columns; // top-left origin
                var readable = FlipbookFileUtility.MakeReadable(frames[i], finalCellW, finalCellH);
                if (readable == null)
                {
                    FlipbookGeneratorLog.Error($"Failed to read frame {i}: {frames[i].name}");
                    UnityEngine.Object.DestroyImmediate(sheet);
                    return null;
                }

                var framePixels = readable.GetPixels32();
                if (!hasAlpha)
                {
                    for (var p = 0; p < framePixels.Length; p++)
                        framePixels[p].a = 255;
                }
                sheet.SetPixels32(col * finalCellW, row * finalCellH, finalCellW, finalCellH, framePixels);
                UnityEngine.Object.DestroyImmediate(readable);
            }

            sheet.Apply();

            var pngBytes = sheet.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(sheet);

            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
                FlipbookFileUtility.EnsureAssetFolderExists(directory);

            File.WriteAllBytes(outputPath, pngBytes);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);

            var actualFormat = FlipbookFileUtility.ResolveTextureFormat(hasAlpha, compressionPreference);
            var targetMaxSize = Math.Max(32, Math.Min(8192, Math.Max(sheetWidth, sheetHeight)));

            if (AssetImporter.GetAtPath(outputPath) is TextureImporter importer)
            {
                var targetImporterFormat = FlipbookFileUtility.ResolveImporterFormat(hasAlpha, compressionPreference);
                ApplySheetImporterSettings(importer, targetMaxSize, hasAlpha, targetImporterFormat);
                importer.SaveAndReimport();

                var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
                if (imported != null)
                {
                    if (targetImporterFormat == TextureImporterFormat.BC7 && imported.format != TextureFormat.BC7)
                    {
                        FlipbookGeneratorLog.Warn(
                            $"BC7 compression did not apply to {outputPath} (got {imported.format}); falling back to DXT5.");
                        ApplySheetImporterSettings(importer, targetMaxSize, hasAlpha, TextureImporterFormat.DXT5);
                        importer.SaveAndReimport();
                        imported = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
                    }

                    if (imported != null)
                        actualFormat = imported.format;
                }
            }

            FlipbookGeneratorLog.Info(
                $"Sprite sheet saved: {outputPath} ({columns}x{rows}, {sheetWidth}x{sheetHeight}px, " +
                $"cell={finalCellW}x{finalCellH}, alpha={hasAlpha}, format={actualFormat})");

            return new FlipbookSheetResult(
                columns, rows, frames.Length, finalCellW, finalCellH, hasAlpha, actualFormat, outputPath);
        }

        private static void ApplySheetImporterSettings(
            TextureImporter importer,
            int maxTextureSize,
            bool hasAlpha,
            TextureImporterFormat standaloneFormat)
        {
            importer.streamingMipmaps = true;
            importer.mipmapEnabled = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = maxTextureSize;
            importer.sRGBTexture = true;
            importer.alphaSource = hasAlpha
                ? TextureImporterAlphaSource.FromInput
                : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = hasAlpha;
            importer.textureCompression = TextureImporterCompression.Compressed;

            var standalone = importer.GetPlatformTextureSettings("Standalone");
            standalone.overridden = true;
            standalone.maxTextureSize = maxTextureSize;
            standalone.format = standaloneFormat;
            standalone.textureCompression = TextureImporterCompression.Compressed;
            if (standaloneFormat == TextureImporterFormat.BC7)
                standalone.compressionQuality = 50;
            importer.SetPlatformTextureSettings(standalone);
        }

        internal static int CalculateMaxFrames(
            int maxSheetSize,
            int cellWidth = FlipbookLayout.DefaultSheetCellSize,
            int cellHeight = FlipbookLayout.DefaultSheetCellSize)
        {
            return FlipbookLayout.CalculateFramesPerPage(maxSheetSize, cellWidth, cellHeight);
        }

        internal static (int columns, int rows) CalculateGrid(
            int frameCount,
            int cellWidth = FlipbookLayout.DefaultSheetCellSize,
            int cellHeight = FlipbookLayout.DefaultSheetCellSize,
            int maxSheetSize = 4096)
        {
            return FlipbookLayout.CalculatePowerOfTwoGrid(frameCount, cellWidth, cellHeight, maxSheetSize);
        }

    }
}
