using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal sealed class FlipbookArrayResult
    {
        internal int TotalFrames { get; }
        internal int CellWidth { get; }
        internal int CellHeight { get; }
        internal int TextureSize => Math.Max(CellWidth, CellHeight);
        internal bool HasAlpha { get; }
        internal TextureFormat ActualFormat { get; }
        internal bool IsUncompressedFallback { get; }
        internal string SavedPath { get; }

        internal FlipbookArrayResult(
            int totalFrames,
            int cellWidth,
            int cellHeight,
            bool hasAlpha,
            TextureFormat actualFormat,
            bool isUncompressedFallback,
            string savedPath)
        {
            TotalFrames = totalFrames;
            CellWidth = cellWidth;
            CellHeight = cellHeight;
            HasAlpha = hasAlpha;
            ActualFormat = actualFormat;
            IsUncompressedFallback = isUncompressedFallback;
            SavedPath = savedPath;
        }
    }

    internal static class FlipbookArrayBuilder
    {
        internal static bool IsPcStandaloneTarget(BuildTarget target)
        {
            return target == BuildTarget.StandaloneWindows
                || target == BuildTarget.StandaloneWindows64;
        }

        internal static FlipbookArrayResult Build(
            Texture2D[] frames,
            string outputPath,
            int cellWidth = FlipbookLayout.DefaultArrayCellSize,
            int cellHeight = FlipbookLayout.DefaultArrayCellSize,
            bool? hasAlphaOverride = null,
            CompressionPreference compressionPreference = CompressionPreference.SizePriority,
            BuildTarget? buildTargetOverride = null)
        {
            if (frames == null || frames.Length == 0)
            {
                FlipbookGeneratorLog.Error("No frames provided to FlipbookArrayBuilder.");
                return null;
            }

            var finalW = FlipbookLayout.RoundToMultipleOf4(cellWidth, 4, 4096);
            var finalH = FlipbookLayout.RoundToMultipleOf4(cellHeight, 4, 4096);
            var hasAlpha = hasAlphaOverride ?? FlipbookFileUtility.HasTransparency(frames);

            var activeTarget = buildTargetOverride ?? EditorUserBuildSettings.activeBuildTarget;
            var isPcTarget = IsPcStandaloneTarget(activeTarget);
            var isUncompressedFallback = !isPcTarget;

            var activeFormat = isPcTarget
                ? FlipbookFileUtility.ResolveTextureFormat(hasAlpha, compressionPreference)
                : TextureFormat.RGBA32;

            if (isUncompressedFallback)
            {
                FlipbookGeneratorLog.Warn(
                    $"BuildTarget が PC (Windows) ではないため（現在: {activeTarget}）、Texture2DArray を無圧縮 (RGBA32) で生成します。");
            }

            Texture2DArray texArray = null;
            try
            {
                for (var i = 0; i < frames.Length; i++)
                {
                    var readable = FlipbookFileUtility.MakeReadable(frames[i], finalW, finalH);
                    if (readable == null)
                    {
                        FlipbookGeneratorLog.Error($"Failed to read frame {i}: {frames[i].name}");
                        if (texArray != null) UnityEngine.Object.DestroyImmediate(texArray);
                        return null;
                    }

                    try
                    {
                        if (!hasAlpha)
                        {
                            var pixels = readable.GetPixels32();
                            for (var p = 0; p < pixels.Length; p++)
                                pixels[p].a = 255;
                            readable.SetPixels32(pixels);
                            readable.Apply(false, false);
                        }

                        if (activeFormat != TextureFormat.RGBA32)
                        {
                            EditorUtility.CompressTexture(readable, activeFormat, TextureCompressionQuality.Normal);
                            readable.Apply(false, false);

                            if (i == 0 && activeFormat == TextureFormat.BC7 && readable.format != TextureFormat.BC7)
                            {
                                FlipbookGeneratorLog.Warn(
                                    $"BC7 compression failed for Texture2DArray (got {readable.format}); falling back to DXT5.");
                                UnityEngine.Object.DestroyImmediate(readable);
                                readable = FlipbookFileUtility.MakeReadable(frames[i], finalW, finalH);
                                if (readable == null)
                                {
                                    FlipbookGeneratorLog.Error($"Failed to re-read frame {i} for DXT5 fallback.");
                                    return null;
                                }
                                activeFormat = TextureFormat.DXT5;
                                EditorUtility.CompressTexture(readable, activeFormat, TextureCompressionQuality.Normal);
                                readable.Apply(false, false);
                            }

                            if (i == 0)
                            {
                                activeFormat = readable.format;
                                texArray = new Texture2DArray(finalW, finalH, frames.Length, activeFormat, false, false);
                            }

                            var raw = readable.GetRawTextureData<byte>();
                            texArray.SetPixelData(raw, 0, i);
                        }
                        else
                        {
                            if (i == 0)
                                texArray = new Texture2DArray(finalW, finalH, frames.Length, TextureFormat.RGBA32, false, false);

                            texArray.SetPixels32(readable.GetPixels32(), i);
                        }
                    }
                    finally
                    {
                        if (readable != null)
                            UnityEngine.Object.DestroyImmediate(readable);
                    }
                }

                texArray.Apply(false, true);

                var directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory))
                    FlipbookFileUtility.EnsureAssetFolderExists(directory);

                // Preserve existing asset GUID on overwrite via CopySerialized
                var existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(outputPath);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(texArray, existing);
                    EditorUtility.SetDirty(existing);
                    AssetDatabase.SaveAssets();
                    UnityEngine.Object.DestroyImmediate(texArray);
                    texArray = null;
                }
                else
                {
                    AssetDatabase.CreateAsset(texArray, outputPath);
                    AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);
                    texArray = null; // owned by AssetDatabase
                }
            }
            catch
            {
                if (texArray != null)
                    UnityEngine.Object.DestroyImmediate(texArray);
                throw;
            }

            FlipbookGeneratorLog.Info(
                $"Texture2DArray saved: {outputPath} ({frames.Length} slices, {finalW}x{finalH}px, " +
                $"alpha={hasAlpha}, format={activeFormat})");

            return new FlipbookArrayResult(
                frames.Length, finalW, finalH, hasAlpha, activeFormat, isUncompressedFallback, outputPath);
        }
    }
}
