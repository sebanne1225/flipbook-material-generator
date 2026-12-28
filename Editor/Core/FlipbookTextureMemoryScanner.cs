using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal sealed class FlipbookTextureEntry
    {
        internal Texture Texture { get; }
        internal string Name { get; }
        internal string AssetPath { get; }
        internal int Width { get; }
        internal int Height { get; }
        internal int Slices { get; }
        internal TextureFormat Format { get; }
        internal bool HasMipmaps { get; }
        internal long Bytes { get; }
        internal GameObject SourceObject { get; }

        internal FlipbookTextureEntry(
            Texture texture,
            string assetPath,
            int width,
            int height,
            int slices,
            TextureFormat format,
            bool hasMipmaps,
            long bytes,
            GameObject sourceObject)
        {
            Texture = texture;
            Name = texture != null ? texture.name : string.Empty;
            AssetPath = assetPath ?? string.Empty;
            Width = width;
            Height = height;
            Slices = slices;
            Format = format;
            HasMipmaps = hasMipmaps;
            Bytes = bytes;
            SourceObject = sourceObject;
        }
    }

    internal sealed class FlipbookMemoryScanResult
    {
        internal IReadOnlyList<FlipbookTextureEntry> Entries { get; }
        internal long TotalBytes { get; }
        internal long ThresholdBytes { get; }

        internal int TextureCount => Entries.Count;
        internal float TotalMegabytes => TotalBytes / (1024f * 1024f);
        internal float ThresholdMegabytes => ThresholdBytes / (1024f * 1024f);
        internal bool ExceedsThreshold => TotalBytes > ThresholdBytes;

        internal FlipbookMemoryScanResult(
            IReadOnlyList<FlipbookTextureEntry> entries,
            long totalBytes,
            long thresholdBytes)
        {
            Entries = entries;
            TotalBytes = totalBytes;
            ThresholdBytes = thresholdBytes;
        }

        internal string BuildFormatSummary()
        {
            if (Entries.Count == 0) return string.Empty;
            var counts = new Dictionary<TextureFormat, int>();
            for (var i = 0; i < Entries.Count; i++)
            {
                var fmt = Entries[i].Format;
                counts[fmt] = counts.TryGetValue(fmt, out var c) ? c + 1 : 1;
            }
            return string.Join(", ", counts
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key}×{kv.Value}"));
        }

        internal string BuildReportTitle()
        {
            return $"Flipbook テクスチャ合計 {TotalMegabytes:F1} MB（{ThresholdMegabytes:F0} MB 超過・{TextureCount} 枚）";
        }

        internal string BuildReportDetails(int maxListed = 8)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"アバター内の Flipbook 画像が {ThresholdMegabytes:F0} MB を超えています。");
            sb.AppendLine($"合計: {TotalMegabytes:F1} MB / {TextureCount} 枚（形式: {BuildFormatSummary()}）");

            var ordered = Entries.OrderByDescending(e => e.Bytes).ToList();
            var shown = Math.Min(ordered.Count, maxListed);
            if (shown > 0)
            {
                sb.AppendLine();
                sb.AppendLine("内訳:");
                for (var i = 0; i < shown; i++)
                {
                    var e = ordered[i];
                    var mb = e.Bytes / (1024f * 1024f);
                    var sliceInfo = e.Slices > 1 ? $"×{e.Slices}" : "";
                    sb.AppendLine($"・{e.Name} ({e.Width}x{e.Height}{sliceInfo}, {e.Format}) : {mb:F1} MB");
                }
                if (ordered.Count > shown)
                {
                    sb.AppendLine($"ほか {ordered.Count - shown} 枚");
                }
            }

            return sb.ToString().TrimEnd();
        }
    }

    internal static class FlipbookTextureMemoryScanner
    {
        internal const long DefaultReportThresholdBytes = 30L * 1024L * 1024L; // 30 MB

        private const string ArrayShaderName = "Sebanne/FlipbookArrayShader";
        private const string SequenceShaderName = "Sebanne/FlipbookSequenceShader";
        private const string GeneratedFolderSegment = "/Generated_Flipbook/";

        internal static FlipbookMemoryScanResult ScanAvatar(
            GameObject avatarRoot,
            long thresholdBytes = DefaultReportThresholdBytes)
        {
            var entries = new List<FlipbookTextureEntry>();
            if (avatarRoot == null)
                return new FlipbookMemoryScanResult(entries, 0, thresholdBytes);

            var seenTextureIds = new HashSet<int>();
            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            long totalBytes = 0;

            for (var r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                if (renderer == null) continue;
                if (IsUnderEditorOnly(renderer.transform, avatarRoot.transform)) continue;

                var materials = renderer.sharedMaterials;
                if (materials == null) continue;

                for (var m = 0; m < materials.Length; m++)
                {
                    var mat = materials[m];
                    if (mat == null || mat.shader == null) continue;

                    var tex = ExtractFlipbookTexture(mat);
                    if (tex == null) continue;

                    var id = tex.GetInstanceID();
                    if (!seenTextureIds.Add(id)) continue;

                    var entry = CreateEntry(tex, renderer.gameObject);
                    if (entry == null) continue;

                    entries.Add(entry);
                    totalBytes += entry.Bytes;
                }
            }

            return new FlipbookMemoryScanResult(entries, totalBytes, thresholdBytes);
        }

        internal static Texture ExtractFlipbookTexture(Material mat)
        {
            if (mat == null || mat.shader == null) return null;
            var shaderName = mat.shader.name ?? string.Empty;

            if (string.Equals(shaderName, ArrayShaderName, StringComparison.Ordinal)
                || string.Equals(shaderName, SequenceShaderName, StringComparison.Ordinal))
            {
                return mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            }

            if (IsLilToonShader(shaderName))
            {
                if (mat.HasProperty("_Main2ndTex"))
                {
                    var main2nd = mat.GetTexture("_Main2ndTex");
                    if (IsGeneratedFlipbookAsset(main2nd))
                        return main2nd;
                }

                if (mat.HasProperty("_MainTex"))
                {
                    var mainTex = mat.GetTexture("_MainTex");
                    if (IsGeneratedFlipbookAsset(mainTex))
                        return mainTex;
                }
            }

            return null;
        }

        private static bool IsLilToonShader(string shaderName)
        {
            return shaderName.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsGeneratedFlipbookAsset(Texture tex)
        {
            if (tex == null) return false;
            var path = AssetDatabase.GetAssetPath(tex);
            if (string.IsNullOrEmpty(path)) return false;
            return path.Replace('\\', '/').IndexOf(GeneratedFolderSegment, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsUnderEditorOnly(Transform current, Transform root)
        {
            var t = current;
            while (t != null)
            {
                if (t.CompareTag(FlipbookConstants.EditorOnlyTag))
                    return true;
                if (t == root) break;
                t = t.parent;
            }
            return false;
        }

        private static FlipbookTextureEntry CreateEntry(Texture tex, GameObject sourceObject)
        {
            var path = AssetDatabase.GetAssetPath(tex);
            if (tex is Texture2D tex2D)
            {
                var hasMips = tex2D.mipmapCount > 1;
                var bytes = FlipbookGeneratorUtility.CalculateTextureBytes(
                    tex2D.width, tex2D.height, 1, tex2D.format, hasMips);
                return new FlipbookTextureEntry(
                    tex2D, path, tex2D.width, tex2D.height, 1, tex2D.format, hasMips, bytes, sourceObject);
            }

            if (tex is Texture2DArray texArray)
            {
                var hasMips = texArray.mipmapCount > 1;
                var bytes = FlipbookGeneratorUtility.CalculateTextureBytes(
                    texArray.width, texArray.height, texArray.depth, texArray.format, hasMips);
                return new FlipbookTextureEntry(
                    texArray, path, texArray.width, texArray.height, texArray.depth, texArray.format, hasMips, bytes, sourceObject);
            }

            return null;
        }
    }
}
