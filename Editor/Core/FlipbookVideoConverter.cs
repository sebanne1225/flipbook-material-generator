using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Sebanne.FlipbookMaterialGenerator.Editor
{
    internal static class FlipbookVideoConverter
    {
        private static readonly string[] VideoExtensions = { ".mp4", ".webm", ".mov", ".avi", ".mkv", ".gif" };
        private static HashSet<string> _cachedVideoDecoders;

        internal sealed class VideoInfo
        {
            internal float Fps;
            internal int Width;
            internal int Height;
            internal float Duration;
            internal bool HasAudioTrack;
            internal string CodecName;
            internal string PixelFormat;
            internal bool HasAlphaModeTag;

            internal bool IsGif => string.Equals(CodecName, "gif", StringComparison.OrdinalIgnoreCase);

            internal bool HasPotentialAlpha
            {
                get
                {
                    if (HasAlphaModeTag || IsGif) return true;
                    if (string.IsNullOrEmpty(PixelFormat)) return false;
                    var pf = PixelFormat.ToLowerInvariant();
                    return pf.Contains("yuva")
                        || pf.Contains("rgba")
                        || pf.Contains("bgra")
                        || pf.Contains("argb")
                        || pf.Contains("abgr")
                        || pf == "pal8";
                }
            }
        }

        internal sealed class ExtractionPlan
        {
            internal bool CanProceed;
            internal string InputDecoder;
            internal string CacheModeTag;
            internal string VideoFilter;
            internal string ErrorMessage;
        }

        internal static bool IsVideoFile(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            var ext = Path.GetExtension(assetPath);
            return VideoExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsFFmpegAvailable()
        {
            try
            {
                var psi = new ProcessStartInfo("ffmpeg", "-version")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(psi))
                {
                    proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit(5000);
                    return proc.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static bool HasVideoDecoder(string decoderName)
        {
            if (string.IsNullOrEmpty(decoderName)) return false;
            if (_cachedVideoDecoders == null)
                _cachedVideoDecoders = QueryAvailableVideoDecoders();
            return _cachedVideoDecoders.Contains(decoderName);
        }

        internal static HashSet<string> ParseVideoDecodersOutput(string output)
        {
            var decoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(output)) return decoders;

            var regex = new Regex(@"^\s*V\S{5}\s+(\S+)", RegexOptions.Multiline);
            foreach (Match m in regex.Matches(output))
            {
                decoders.Add(m.Groups[1].Value.Trim());
            }
            return decoders;
        }

        private static HashSet<string> QueryAvailableVideoDecoders()
        {
            try
            {
                var psi = new ProcessStartInfo("ffmpeg", "-hide_banner -decoders")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(psi))
                {
                    var output = proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit(5000);
                    if (proc.ExitCode == 0)
                        return ParseVideoDecodersOutput(output);
                }
            }
            catch (Exception e)
            {
                FlipbookGeneratorLog.Warn($"Failed to query ffmpeg decoders: {e.Message}");
            }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        internal static VideoInfo Probe(string fullPath)
        {
            try
            {
                var psi = new ProcessStartInfo("ffprobe",
                    $"-v error -select_streams v:0 -show_entries stream=r_frame_rate,width,height,codec_name,pix_fmt,duration,nb_frames:stream_tags=alpha_mode -show_entries format=duration -of json \"{fullPath}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(psi))
                {
                    var output = proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit(10000);
                    if (proc.ExitCode != 0) return null;
                    var info = ParseProbeOutput(output);
                    info.HasAudioTrack = !info.IsGif && CheckAudioTrack(fullPath);
                    return info;
                }
            }
            catch (Exception e)
            {
                FlipbookGeneratorLog.Error($"ffprobe failed: {e.Message}");
                return null;
            }
        }

        internal static ExtractionPlan BuildExtractionPlan(
            VideoInfo info,
            string fullPath,
            float fps,
            int maxResolution,
            Func<string, bool> hasDecoder = null)
        {
            var decoderCheck = hasDecoder ?? HasVideoDecoder;
            var fpsStr = fps.ToString("0.####", CultureInfo.InvariantCulture);
            var baseScale = $"fps={fpsStr},scale={maxResolution}:{maxResolution}:force_original_aspect_ratio=decrease";
            var ext = string.IsNullOrEmpty(fullPath) ? "" : Path.GetExtension(fullPath);

            var codec = info?.CodecName?.ToLowerInvariant() ?? "";
            var isGif = (info != null && info.IsGif) || string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase);

            if (isGif)
            {
                return new ExtractionPlan
                {
                    CanProceed = true,
                    InputDecoder = null,
                    CacheModeTag = "v2|gif|rgba",
                    VideoFilter = $"{baseScale},format=rgba",
                };
            }

            var hasAlpha = info != null && info.HasPotentialAlpha;
            if (hasAlpha && (codec == "vp9" || codec == "vp8"))
            {
                var requiredDecoder = codec == "vp9" ? "libvpx-vp9" : "libvpx";
                if (!decoderCheck(requiredDecoder))
                {
                    return new ExtractionPlan
                    {
                        CanProceed = false,
                        InputDecoder = requiredDecoder,
                        CacheModeTag = $"v2|{requiredDecoder}|rgba",
                        ErrorMessage =
                            $"透過 WebM ({codec.ToUpperInvariant()}) の変換に必要なデコーダ '{requiredDecoder}' が現在の FFmpeg に含まれていません。\n" +
                            "透過を失ったまま変換せず中止しました。libvpx / libvpx-vp9 対応の FFmpeg をインストールしてください。",
                    };
                }

                return new ExtractionPlan
                {
                    CanProceed = true,
                    InputDecoder = requiredDecoder,
                    CacheModeTag = $"v2|{requiredDecoder}|rgba",
                    VideoFilter = $"{baseScale},format=rgba",
                };
            }

            if (hasAlpha)
            {
                return new ExtractionPlan
                {
                    CanProceed = true,
                    InputDecoder = null,
                    CacheModeTag = $"v2|alpha-{codec}|rgba",
                    VideoFilter = $"{baseScale},format=rgba",
                };
            }

            return new ExtractionPlan
            {
                CanProceed = true,
                InputDecoder = null,
                CacheModeTag = "v2|default",
                VideoFilter = baseScale,
            };
        }

        internal static Texture2D[] ExtractFrames(string fullPath, float fps, int maxResolution,
            float startTime = 0f, float duration = 0f)
        {
            return ExtractFrames(fullPath, fps, maxResolution, startTime, duration, out _);
        }

        internal static Texture2D[] ExtractFrames(string fullPath, float fps, int maxResolution,
            float startTime, float duration, out string errorMessage, VideoInfo videoInfo = null)
        {
            errorMessage = null;
            var probed = videoInfo ?? Probe(fullPath);
            var plan = BuildExtractionPlan(probed, fullPath, fps, maxResolution);
            if (!plan.CanProceed)
            {
                errorMessage = plan.ErrorMessage;
                FlipbookGeneratorLog.Error(plan.ErrorMessage);
                return Array.Empty<Texture2D>();
            }

            var mtime = File.GetLastWriteTimeUtc(fullPath).Ticks;
            var fpsStr = fps.ToString("0.####", CultureInfo.InvariantCulture);
            var startStr = startTime.ToString("F2", CultureInfo.InvariantCulture);
            var durStr = duration.ToString("F2", CultureInfo.InvariantCulture);
            var cacheKey = $"{fullPath}|{fpsStr}|{maxResolution}|{startStr}|{durStr}|{mtime}|{plan.CacheModeTag}";
            var hash = ComputeShortHash(cacheKey);
            var tempDir = Path.Combine(Path.GetTempPath(), "FlipbookFrames", hash);

            try
            {
                // Cache hit: reuse existing PNGs
                var cached = Directory.Exists(tempDir) && Directory.GetFiles(tempDir, "*.png").Length > 0;
                if (cached)
                {
                    FlipbookGeneratorLog.Info($"Using cached frames ({plan.CacheModeTag}).");
                }
                else
                {
                    Directory.CreateDirectory(tempDir);
                    EditorUtility.DisplayProgressBar("Flipbook Material Generator", "動画を PNG に変換中...", 0.5f);

                    var outputPattern = Path.Combine(tempDir, "frame_%04d.png").Replace('\\', '/');

                    var hasTrim = startTime > 0f || duration > 0f;
                    var ssArg = hasTrim ? $"-ss {startStr} " : "";
                    var decoderArg = !string.IsNullOrEmpty(plan.InputDecoder) ? $"-c:v {plan.InputDecoder} " : "";
                    var tArg = duration > 0f ? $"-t {durStr} " : "";

                    var args = $"{ssArg}{decoderArg}-i \"{fullPath}\" {tArg}-vf \"{plan.VideoFilter}\" \"{outputPattern}\"";
                    var psi = new ProcessStartInfo("ffmpeg", args)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = false,
                        RedirectStandardError = true,
                    };

                    using (var proc = Process.Start(psi))
                    {
                        var stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit(300000); // 5 min timeout
                        if (proc.ExitCode != 0)
                        {
                            // Clean up partial cache dir on failure
                            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                            errorMessage = !string.IsNullOrEmpty(plan.InputDecoder)
                                ? $"FFmpeg 変換に失敗しました（デコーダ: {plan.InputDecoder}, exit {proc.ExitCode}）。透過を失うため不透明変換へは切り替えず中止しました。"
                                : $"FFmpeg 変換に失敗しました（exit {proc.ExitCode}）。";
                            FlipbookGeneratorLog.Error($"FFmpeg failed (exit {proc.ExitCode}, args={args}): {stderr}");
                            return Array.Empty<Texture2D>();
                        }
                    }
                }

                EditorUtility.DisplayProgressBar("Flipbook Material Generator", "フレームを読み込み中...", 0.8f);

                var pngFiles = Directory.GetFiles(tempDir, "*.png")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (pngFiles.Length == 0)
                {
                    errorMessage = "FFmpeg からフレームを 1 枚も抽出できませんでした。";
                    FlipbookGeneratorLog.Error("FFmpeg produced no frames.");
                    return Array.Empty<Texture2D>();
                }

                var frames = new List<Texture2D>(pngFiles.Length);
                foreach (var pngFile in pngFiles)
                {
                    var bytes = File.ReadAllBytes(pngFile);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                    if (tex.LoadImage(bytes))
                    {
                        frames.Add(tex);
                    }
                    else
                    {
                        FlipbookGeneratorLog.Warn($"Failed to load frame: {pngFile}");
                        UnityEngine.Object.DestroyImmediate(tex);
                    }
                }

                if (frames.Count == 0)
                {
                    errorMessage = "抽出した PNG フレームを読み込めませんでした。";
                    FlipbookGeneratorLog.Error("No frames could be loaded from FFmpeg output.");
                    return Array.Empty<Texture2D>();
                }

                FlipbookGeneratorLog.Info($"Extracted {frames.Count} frame(s) from video ({plan.CacheModeTag}).");
                return frames.ToArray();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        internal static AudioClip ExtractAudio(string videoFullPath, string outputAssetDir, string baseName,
            float startTime = 0f, float duration = 0f)
        {
            var wavFileName = $"{baseName}_audio.wav";
            var wavAssetPath = $"{outputAssetDir}/{wavFileName}";
            var wavFullPath = Path.GetFullPath(wavAssetPath);

            // Ensure output directory exists on disk
            var dirFullPath = Path.GetDirectoryName(wavFullPath);
            if (!string.IsNullOrEmpty(dirFullPath) && !Directory.Exists(dirFullPath))
                Directory.CreateDirectory(dirFullPath);

            // Cache check: skip extraction if WAV exists with matching settings
            var mtime = File.GetLastWriteTimeUtc(videoFullPath).Ticks;
            var startStr = startTime.ToString("F2", CultureInfo.InvariantCulture);
            var durStr = duration.ToString("F2", CultureInfo.InvariantCulture);
            var cacheKey = $"{videoFullPath}|{startStr}|{durStr}|{mtime}";
            var cacheKeyPath = Path.Combine(dirFullPath, "audio_cache_key.txt");
            if (File.Exists(wavFullPath) && File.Exists(cacheKeyPath) && File.ReadAllText(cacheKeyPath) == cacheKey)
            {
                var existingClip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavAssetPath);
                if (existingClip != null)
                {
                    FlipbookGeneratorLog.Info("Using cached audio.");
                    return existingClip;
                }
            }

            // Remove existing WAV files in Audio/ to prevent accumulation
            var existingWavs = AssetDatabase.FindAssets("t:AudioClip", new[] { outputAssetDir });
            foreach (var guid in existingWavs)
                FlipbookFileUtility.DeleteFileAndMeta(AssetDatabase.GUIDToAssetPath(guid));

            try
            {
                EditorUtility.DisplayProgressBar("Flipbook Material Generator", "音声を抽出中...", 0.5f);

                var hasTrim = startTime > 0f || duration > 0f;
                var ssArg = hasTrim ? $"-ss {startStr} " : "";
                var tArg = duration > 0f ? $"-t {durStr} " : "";

                var ffmpegArgs = $"-y {ssArg}-i \"{videoFullPath}\" {tArg}-vn -acodec pcm_s16le \"{wavFullPath}\"";
                var psi = new ProcessStartInfo("ffmpeg", ffmpegArgs)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = true,
                };

                using (var proc = Process.Start(psi))
                {
                    var stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(60000);
                    if (proc.ExitCode != 0)
                    {
                        FlipbookGeneratorLog.Error($"FFmpeg audio extraction failed (exit {proc.ExitCode}): {stderr}");
                        return null;
                    }
                }

                File.WriteAllText(cacheKeyPath, cacheKey);

                AssetDatabase.ImportAsset(wavAssetPath, ImportAssetOptions.ForceUpdate);

                if (AssetImporter.GetAtPath(wavAssetPath) is AudioImporter audioImporter)
                {
                    audioImporter.loadInBackground = true;
                    audioImporter.SaveAndReimport();
                }

                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavAssetPath);
                if (clip == null)
                {
                    FlipbookGeneratorLog.Error($"Failed to load extracted audio: {wavAssetPath}");
                    return null;
                }

                FlipbookGeneratorLog.Info($"Audio extracted: {wavAssetPath}");
                return clip;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static bool CheckAudioTrack(string fullPath)
        {
            try
            {
                var psi = new ProcessStartInfo("ffprobe",
                    $"-v error -select_streams a:0 -show_entries stream=codec_type -of csv=p=0 \"{fullPath}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(psi))
                {
                    var output = proc.StandardOutput.ReadToEnd().Trim();
                    proc.StandardError.ReadToEnd();
                    proc.WaitForExit(5000);
                    return proc.ExitCode == 0 && !string.IsNullOrEmpty(output);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static VideoInfo ParseProbeOutput(string json)
        {
            var info = new VideoInfo();
            if (string.IsNullOrEmpty(json)) return info;

            // r_frame_rate: "30/1" or "30000/1001"
            var fpsMatch = Regex.Match(json, @"""r_frame_rate""\s*:\s*""(\d+)/(\d+)""");
            if (fpsMatch.Success)
            {
                var num = float.Parse(fpsMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var den = float.Parse(fpsMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                if (den > 0) info.Fps = num / den;
            }

            var widthMatch = Regex.Match(json, @"""width""\s*:\s*(\d+)");
            if (widthMatch.Success)
                info.Width = int.Parse(widthMatch.Groups[1].Value, CultureInfo.InvariantCulture);

            var heightMatch = Regex.Match(json, @"""height""\s*:\s*(\d+)");
            if (heightMatch.Success)
                info.Height = int.Parse(heightMatch.Groups[1].Value, CultureInfo.InvariantCulture);

            var codecMatch = Regex.Match(json, @"""codec_name""\s*:\s*""([^""]+)""");
            if (codecMatch.Success)
                info.CodecName = codecMatch.Groups[1].Value;

            var pixFmtMatch = Regex.Match(json, @"""pix_fmt""\s*:\s*""([^""]+)""");
            if (pixFmtMatch.Success)
                info.PixelFormat = pixFmtMatch.Groups[1].Value;

            var alphaModeMatch = Regex.Match(json, @"""alpha_mode""\s*:\s*""([^""]+)""");
            if (alphaModeMatch.Success)
                info.HasAlphaModeTag = alphaModeMatch.Groups[1].Value == "1";

            // Prefer format.duration if present (last duration match in ffprobe json is usually format.duration)
            var durationMatches = Regex.Matches(json, @"""duration""\s*:\s*""([\d.]+)""");
            for (var i = durationMatches.Count - 1; i >= 0; i--)
            {
                if (float.TryParse(durationMatches[i].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dur)
                    && dur > 0f)
                {
                    info.Duration = dur;
                    break;
                }
            }

            // Fallback for animated GIFs missing duration metadata: nb_frames / fps
            if (info.Duration <= 0f && info.Fps > 0f)
            {
                var nbFramesMatch = Regex.Match(json, @"""nb_frames""\s*:\s*""(\d+)""");
                if (nbFramesMatch.Success
                    && int.TryParse(nbFramesMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nbFrames)
                    && nbFrames > 0)
                {
                    info.Duration = nbFrames / info.Fps;
                }
            }

            return info;
        }

        private static string ComputeShortHash(string input)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
                var sb = new StringBuilder(16);
                for (var i = 0; i < 8; i++)
                    sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
