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
        internal int TextureSize { get; }
        internal string SavedPath { get; }

        internal FlipbookSheetResult(int columns, int rows, int totalFrames, int textureSize, string savedPath)
        {
            Columns = columns;
            Rows = rows;
            TotalFrames = totalFrames;
            TextureSize = textureSize;
            SavedPath = savedPath;
        }
    }

    internal static class FlipbookSheetBuilder
    {
        internal static FlipbookSheetResult Build(Texture2D[] frames, string outputPath, int maxSheetSize)
        {
            if (frames == null || frames.Length == 0)
            {
                FlipbookGeneratorLog.Error("No frames provided to FlipbookSheetBuilder.");
                return null;
            }

            var layout = FlipbookLayout.CalculateSheetLayout(
                frames.Length, maxSheetSize,
                FlipbookLayout.DefaultSheetCellSize, FlipbookLayout.DefaultSheetCellSize);
            var columns = layout.Columns;
            var rows = layout.Rows;
            var cellWidth = layout.CellWidth;
            var cellHeight = layout.CellHeight;
            var sheetWidth = layout.SheetWidth;
            var sheetHeight = layout.SheetHeight;

            if (cellWidth < FlipbookLayout.DefaultSheetCellSize || cellHeight < FlipbookLayout.DefaultSheetCellSize)
            {
                FlipbookGeneratorLog.Warn(
                    $"Frame size reduced to {cellWidth}x{cellHeight}px to fit within {maxSheetSize}x{maxSheetSize}.");
            }

            var sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGBA32, false);
            var clearPixels = new Color32[sheetWidth * sheetHeight];
            sheet.SetPixels32(clearPixels);

            for (var i = 0; i < frames.Length; i++)
            {
                var col = i % columns;
                var row = rows - 1 - i / columns; // top-left origin
                var readable = FlipbookFileUtility.MakeReadable(frames[i], cellWidth, cellHeight);
                if (readable == null)
                {
                    FlipbookGeneratorLog.Error($"Failed to read frame {i}: {frames[i].name}");
                    UnityEngine.Object.DestroyImmediate(sheet);
                    return null;
                }

                sheet.SetPixels(col * cellWidth, row * cellHeight, cellWidth, cellHeight,
                    readable.GetPixels());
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

            if (AssetImporter.GetAtPath(outputPath) is TextureImporter importer)
            {
                importer.streamingMipmaps = true;
                importer.SaveAndReimport();
            }

            FlipbookGeneratorLog.Info(
                $"Sprite sheet saved: {outputPath} ({columns}x{rows}, {sheetWidth}x{sheetHeight}px)");

            return new FlipbookSheetResult(columns, rows, frames.Length, Math.Max(cellWidth, cellHeight), outputPath);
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
