using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal static class FlipbookFileUtility
    {
        internal static void DeleteFileAndMeta(string assetPath)
        {
            var fullPath = Path.GetFullPath(assetPath);
            if (File.Exists(fullPath)) File.Delete(fullPath);
            var metaPath = fullPath + ".meta";
            if (File.Exists(metaPath)) File.Delete(metaPath);
        }

        internal static void DeleteFolderAndMeta(string assetPath)
        {
            var fullPath = Path.GetFullPath(assetPath);
            if (Directory.Exists(fullPath)) Directory.Delete(fullPath, true);
            var metaPath = fullPath + ".meta";
            if (File.Exists(metaPath)) File.Delete(metaPath);
        }

        internal static void EnsureAssetFolderExists(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            var parts = path.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        internal static (int width, int height) GetSourceDimensions(Texture2D texture)
        {
            if (texture == null) return (0, 0);

            var assetPath = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(assetPath) && AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.GetSourceTextureWidthAndHeight(out var srcWidth, out var srcHeight);
                if (srcWidth > 0 && srcHeight > 0)
                    return (srcWidth, srcHeight);
            }

            return (texture.width, texture.height);
        }

        internal static (int width, int height) GetSourceDimensionsAtPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return (0, 0);

            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.GetSourceTextureWidthAndHeight(out var srcWidth, out var srcHeight);
                if (srcWidth > 0 && srcHeight > 0)
                    return (srcWidth, srcHeight);
            }

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            return tex != null ? (tex.width, tex.height) : (0, 0);
        }

        internal static Texture2D MakeReadable(Texture2D source, int width, int height)
        {
            var prev = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(
                width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;

            var readable = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            readable.Apply();

            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return readable;
        }

        internal static bool HasAlphaChannel(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.RGB24:
                case TextureFormat.DXT1:
                case TextureFormat.DXT1Crunched:
                case TextureFormat.RGB565:
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC2_RGB:
                case TextureFormat.PVRTC_RGB2:
                case TextureFormat.PVRTC_RGB4:
                case TextureFormat.BC4:
                case TextureFormat.BC5:
                case TextureFormat.BC6H:
                    return false;
                default:
                    return true;
            }
        }

        internal static bool HasTransparency(Texture2D[] frames)
        {
            if (frames == null || frames.Length == 0) return false;

            for (var i = 0; i < frames.Length; i++)
            {
                var frame = frames[i];
                if (frame == null) continue;
                if (!HasAlphaChannel(frame.format)) continue;

                Color32[] pixels;
                Texture2D temp = null;
                try
                {
                    if (frame.isReadable)
                    {
                        pixels = frame.GetPixels32();
                    }
                    else
                    {
                        temp = MakeReadable(frame, frame.width, frame.height);
                        pixels = temp.GetPixels32();
                    }

                    for (var p = 0; p < pixels.Length; p++)
                    {
                        if (pixels[p].a < 255)
                            return true;
                    }
                }
                finally
                {
                    if (temp != null)
                        Object.DestroyImmediate(temp);
                }
            }

            return false;
        }

        internal static TextureImporterFormat ResolveImporterFormat(
            bool hasAlpha,
            CompressionPreference preference)
        {
            if (hasAlpha || preference == CompressionPreference.QualityPriority)
                return TextureImporterFormat.BC7;
            return TextureImporterFormat.DXT1;
        }

        internal static TextureFormat ResolveTextureFormat(
            bool hasAlpha,
            CompressionPreference preference)
        {
            if (hasAlpha || preference == CompressionPreference.QualityPriority)
                return TextureFormat.BC7;
            return TextureFormat.DXT1;
        }
    }
}
