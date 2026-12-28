using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sebanne.FlipbookMaterialGenerator.Editor.Tests
{
    public sealed class FlipbookMaterialGeneratorTests
    {
        private readonly List<UnityEngine.Object> _cleanupObjects = new List<UnityEngine.Object>();
        private readonly List<string> _cleanupAssetFolders = new List<string>();

        [TearDown]
        public void TearDown()
        {
            for (var i = _cleanupObjects.Count - 1; i >= 0; i--)
            {
                var obj = _cleanupObjects[i];
                if (obj != null && !EditorUtility.IsPersistent(obj) && !AssetDatabase.Contains(obj))
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }
            _cleanupObjects.Clear();

            for (var i = _cleanupAssetFolders.Count - 1; i >= 0; i--)
            {
                var folder = _cleanupAssetFolders[i];
                if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder))
                {
                    AssetDatabase.DeleteAsset(folder);
                }
            }
            _cleanupAssetFolders.Clear();
        }

        private Texture2D CreateTrackedTexture(int width = 8, int height = 8, byte alpha = 255)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 128, 64, alpha);
            tex.SetPixels32(pixels);
            tex.Apply();
            _cleanupObjects.Add(tex);
            return tex;
        }

        private string CreateTempAssetFolder()
        {
            var folderName = "_FlipbookTestTemp_" + Guid.NewGuid().ToString("N");
            var folderPath = "Assets/" + folderName;
            var guid = AssetDatabase.CreateFolder("Assets", folderName);
            Assert.IsFalse(string.IsNullOrEmpty(guid), "Failed to create temporary asset folder.");
            _cleanupAssetFolders.Add(folderPath);
            return folderPath;
        }

        private static void WriteSolidPng(string assetPath, int width = 16, int height = 16, byte alpha = 255)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                var pixels = new Color32[width * height];
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(64, 200, 255, alpha);
                tex.SetPixels32(pixels);
                tex.Apply();

                var dir = Path.GetDirectoryName(Path.GetFullPath(assetPath));
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.GetFullPath(assetPath), tex.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}.");
            field.SetValue(target, value);
        }

        // === Existing tests (updated for POT grid & actual compression/mipmap estimates) ===

        [Test]
        public void PageSplitter_CalculateFramesPerPage_AndSplit_ComputesPagesAndEmptySlots()
        {
            Assert.AreEqual(64, FlipbookPageSplitter.CalculateFramesPerPage(2048));
            Assert.AreEqual(16, FlipbookPageSplitter.CalculateFramesPerPage(1024));
            Assert.AreEqual(4, FlipbookPageSplitter.CalculateFramesPerPage(512));

            var frames = new Texture2D[70];
            for (var i = 0; i < frames.Length; i++)
                frames[i] = CreateTrackedTexture();

            var result = FlipbookPageSplitter.Split(frames, 64);
            Assert.IsNotNull(result);
            Assert.AreEqual(2, result.PageCount);
            Assert.AreEqual(70, result.TotalFrames);
            Assert.AreEqual(64, result.Pages[0].Frames.Length);
            Assert.AreEqual(6, result.Pages[1].Frames.Length);
            Assert.AreEqual(58, result.EmptySlots);
        }

        [Test]
        public void SheetBuilder_CalculateGrid_AndBuild_CreatesExpectedSpriteSheet()
        {
            Assert.AreEqual(64, FlipbookSheetBuilder.CalculateMaxFrames(2048));
            Assert.AreEqual((0, 0), FlipbookSheetBuilder.CalculateGrid(0));
            // POT grid for 10 square frames: 4x4 (16 slots), both cols & rows are powers of two
            Assert.AreEqual((4, 4), FlipbookSheetBuilder.CalculateGrid(10));

            var folder = CreateTempAssetFolder();
            var sheetPath = folder + "/Test_Sheet.png";
            var frames = new[]
            {
                CreateTrackedTexture(),
                CreateTrackedTexture(),
                CreateTrackedTexture(),
                CreateTrackedTexture(),
            };

            var sheetResult = FlipbookSheetBuilder.Build(frames, sheetPath, 512);
            Assert.IsNotNull(sheetResult);
            Assert.AreEqual(2, sheetResult.Columns);
            Assert.AreEqual(2, sheetResult.Rows);
            Assert.AreEqual(4, sheetResult.TotalFrames);
            Assert.AreEqual(256, sheetResult.TextureSize);
            Assert.AreEqual(sheetPath, sheetResult.SavedPath);

            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(sheetPath);
            Assert.IsNotNull(imported);
            Assert.AreEqual(512, imported.width);
            Assert.AreEqual(512, imported.height);
        }

        [Test]
        public void FrameLoader_Load_AndLoadAll_IgnoresGeneratedFolderAndRespectsMaxFrames()
        {
            var folder = CreateTempAssetFolder();
            WriteSolidPng(folder + "/frame_01.png");
            WriteSolidPng(folder + "/frame_02.png");
            WriteSolidPng(folder + "/frame_03.png");
            WriteSolidPng(folder + "/Generated_Flipbook/ignored.png");
            AssetDatabase.Refresh();

            var capped = FlipbookFrameLoader.Load(folder, maxFrames: 2);
            Assert.AreEqual(2, capped.Length);
            Assert.AreEqual("frame_01", capped[0].name);
            Assert.AreEqual("frame_02", capped[1].name);

            var all = FlipbookFrameLoader.LoadAll(folder);
            Assert.AreEqual(3, all.Length);
        }

        [Test]
        public void GeneratorUtility_SanitizeSlotName_RemovesInvalidCharsAndFallsBack()
        {
            Assert.AreEqual("My_Effect 01", FlipbookGeneratorUtility.SanitizeSlotName("My_Effect 01"));
            Assert.AreEqual("foo_bar_baz_qux", FlipbookGeneratorUtility.SanitizeSlotName("foo/bar:baz*qux?"));
            Assert.AreEqual("Flipbook", FlipbookGeneratorUtility.SanitizeSlotName("   ...  "));
            Assert.AreEqual("Flipbook", FlipbookGeneratorUtility.SanitizeSlotName(null));
            Assert.IsTrue(FlipbookGeneratorUtility.TryParseSlotNumber("03_Effect", out var num));
            Assert.AreEqual(3, num);
            Assert.IsFalse(FlipbookGeneratorUtility.TryParseSlotNumber("Effect", out _));
        }

        [Test]
        public void GeneratorUtility_EstimateTextureBytes_AndFpsCalculation_MatchesExpectedValues()
        {
            // Texture2DArray: 120 frames of 512x288 DXT1 (no mipmaps) = 8,847,360 bytes (~8.44 MB)
            Assert.AreEqual(
                8847360L,
                FlipbookGeneratorUtility.EstimateTextureBytes(
                    OutputMode.Texture2DArray, 120, 2048, 0, 512, 288, TextureFormat.DXT1));

            // LilToon: 4 frames of 256x256 -> 512x512 DXT1 with mipmaps
            var expected512Dxt1Mip = FlipbookGeneratorUtility.CalculateTextureBytes(512, 512, 1, TextureFormat.DXT1, true);
            Assert.AreEqual(
                expected512Dxt1Mip,
                FlipbookGeneratorUtility.EstimateTextureBytes(
                    OutputMode.LilToon, 4, 2048, 64, 256, 256, TextureFormat.DXT1));

            // MultiPageSequence: 65 frames, fpp=64 -> Page1=2048x2048 (64f) + Page2=256x256 (1f)
            var expectedMps =
                FlipbookGeneratorUtility.CalculateTextureBytes(2048, 2048, 1, TextureFormat.DXT1, true)
                + FlipbookGeneratorUtility.CalculateTextureBytes(256, 256, 1, TextureFormat.DXT1, true);
            Assert.AreEqual(
                expectedMps,
                FlipbookGeneratorUtility.EstimateTextureBytes(
                    OutputMode.MultiPageSequence, 65, 2048, 64, 256, 256, TextureFormat.DXT1));

            Assert.AreEqual(12f, FlipbookGeneratorUtility.CalculateFps(120, 0, 10f), 1e-4f);
            Assert.AreEqual(2f, FlipbookGeneratorUtility.CalculateFps(120, 1, 0f), 1e-4f);
            Assert.AreEqual(0f, FlipbookGeneratorUtility.CalculateFps(120, 0, 0f), 1e-4f);
            Assert.AreEqual(0.1f, FlipbookGeneratorUtility.ClampFps(0f), 1e-4f);
            Assert.AreEqual(15, FlipbookGeneratorUtility.EstimateFrameCount(1.5f, 10f));
            Assert.AreEqual("2 ページ (64f + 6f)", FlipbookGeneratorUtility.BuildSplitPreview(70, 64));
        }

        // === Layout tests (1:1, 16:9, 9:16, 4:3, POT invariant) ===

        [Test]
        public void Layout_AllAspectRatios_ProducePowerOfTwoSheetsFittingMaxSheetSize()
        {
            var aspects = new[]
            {
                (name: "1:1", w: 512, h: 512, expectedCellW: 256, expectedCellH: 256, expectedFpp2048: 64),
                (name: "16:9", w: 1920, h: 1080, expectedCellW: 256, expectedCellH: 128, expectedFpp2048: 128),
                (name: "9:16", w: 1080, h: 1920, expectedCellW: 128, expectedCellH: 256, expectedFpp2048: 128),
                (name: "4:3", w: 1024, h: 768, expectedCellW: 256, expectedCellH: 256, expectedFpp2048: 64),
            };

            foreach (var a in aspects)
            {
                var (cw, ch) = FlipbookLayout.CalculateSheetCellSize(a.w, a.h, 256, keepAspectRatio: true, maxSheetSize: 2048);
                Assert.AreEqual(a.expectedCellW, cw, $"{a.name} cellW");
                Assert.AreEqual(a.expectedCellH, ch, $"{a.name} cellH");
                Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(cw), $"{a.name} cellW POT");
                Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(ch), $"{a.name} cellH POT");
                Assert.AreEqual(a.expectedFpp2048, FlipbookLayout.CalculateFramesPerPage(2048, cw, ch), $"{a.name} fpp");

                foreach (var frameCount in new[] { 1, 2, 5, 10, 32, 64, a.expectedFpp2048 })
                {
                    var layout = FlipbookLayout.CalculateSheetLayout(frameCount, 2048, cw, ch);
                    Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(layout.Columns), $"{a.name} f={frameCount} cols POT");
                    Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(layout.Rows), $"{a.name} f={frameCount} rows POT");
                    Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(layout.SheetWidth), $"{a.name} f={frameCount} sheetW POT");
                    Assert.IsTrue(FlipbookLayout.IsPowerOfTwo(layout.SheetHeight), $"{a.name} f={frameCount} sheetH POT");
                    Assert.LessOrEqual(layout.SheetWidth, 2048, $"{a.name} f={frameCount} sheetW <= max");
                    Assert.LessOrEqual(layout.SheetHeight, 2048, $"{a.name} f={frameCount} sheetH <= max");
                    Assert.GreaterOrEqual(layout.SlotCapacity, frameCount, $"{a.name} f={frameCount} fits");
                }
            }

            // Array 16:9 @ 512px -> 512x288
            var arr16x9 = FlipbookLayout.CalculateArrayLayout(1920, 1080, 512, keepAspectRatio: true);
            Assert.AreEqual(512, arr16x9.CellWidth);
            Assert.AreEqual(288, arr16x9.CellHeight);

            // Quad scales
            var scale16x9 = FlipbookLayout.CalculateQuadScale(1920, 1080, true);
            Assert.AreEqual(1f, scale16x9.x, 1e-4f);
            Assert.AreEqual(0.5625f, scale16x9.y, 1e-4f);
            var scale9x16 = FlipbookLayout.CalculateQuadScale(1080, 1920, true);
            Assert.AreEqual(0.5625f, scale9x16.x, 1e-4f);
            Assert.AreEqual(1f, scale9x16.y, 1e-4f);
            var scaleSquare = FlipbookLayout.CalculateQuadScale(1920, 1080, false);
            Assert.AreEqual(Vector3.one, scaleSquare);
        }

        // === Frame limit tests (SEB-83): exact, +1, large over, existing slot preserved ===

        [Test]
        public void FrameLimit_EvaluatesExact_PlusOne_AndLargeOver_AndPreservesExistingSlotOnStop()
        {
            // Array max is fixed at 256 regardless of sheet size
            Assert.AreEqual(256, FlipbookLayout.CalculateMaxFrames(OutputMode.Texture2DArray, 512));
            Assert.AreEqual(256, FlipbookLayout.CalculateMaxFrames(OutputMode.Texture2DArray, 2048));

            // Exact limit
            var exact = FlipbookLayout.EvaluateFrameLimit(OutputMode.LilToon, 64, 64, allowSingleFrameTrim: false);
            Assert.IsTrue(exact.IsAllowed);
            Assert.AreEqual(64, exact.EffectiveFrameCount);
            Assert.IsFalse(exact.TrimmedSingleFrame);

            // +1 over: blocked for PNG, trimmed for Video
            var plusOnePng = FlipbookLayout.EvaluateFrameLimit(OutputMode.LilToon, 65, 64, allowSingleFrameTrim: false);
            Assert.IsFalse(plusOnePng.IsAllowed);
            Assert.IsFalse(string.IsNullOrEmpty(plusOnePng.Reason));

            var plusOneVideo = FlipbookLayout.EvaluateFrameLimit(OutputMode.LilToon, 65, 64, allowSingleFrameTrim: true);
            Assert.IsTrue(plusOneVideo.IsAllowed);
            Assert.AreEqual(64, plusOneVideo.EffectiveFrameCount);
            Assert.IsTrue(plusOneVideo.TrimmedSingleFrame);

            // Large over: blocked for both PNG and Video
            var largeOverVideo = FlipbookLayout.EvaluateFrameLimit(OutputMode.Texture2DArray, 300, 256, allowSingleFrameTrim: true);
            Assert.IsFalse(largeOverVideo.IsAllowed);
            Assert.IsFalse(string.IsNullOrEmpty(largeOverVideo.Reason));

            // Verify existing slot is NOT cleared when PNG generation stops due to exceeding limit
            var inputFolder = CreateTempAssetFolder();
            var outputRoot = CreateTempAssetFolder();
            var slotDir = outputRoot + "/Generated_Flipbook/01_Existing";
            var sentinelPath = slotDir + "/sentinel.txt";
            Directory.CreateDirectory(Path.GetFullPath(slotDir));
            File.WriteAllText(Path.GetFullPath(sentinelPath), "keep-me");

            // Create 5 PNGs, while Array limit is 256 -> test using LilToon? LilToon might not be installed in bare Unity.
            // Use Texture2DArray with 257 PNGs (small 4x4 PNGs, fast to write) to test real RunGenerate pre-clear stop!
            for (var i = 0; i < 257; i++)
                WriteSolidPng($"{inputFolder}/f_{i:D4}.png", 4, 4);
            AssetDatabase.Refresh();

            var window = ScriptableObject.CreateInstance<FlipbookMaterialGeneratorWindow>();
            _cleanupObjects.Add(window);
            SetPrivateField(window, "_outputMode", OutputMode.Texture2DArray);
            SetPrivateField(window, "_outputFolderMode", OutputFolderMode.Custom);
            SetPrivateField(window, "_outputFolder", AssetDatabase.LoadAssetAtPath<DefaultAsset>(outputRoot));
            SetPrivateField(window, "_outputName", "Existing");
            SetPrivateField(window, "_slotIndex", 1);
            SetPrivateField(window, "_slotFolderNames", new[] { "01_Existing" });
            SetPrivateField(window, "_slotList", new[] { "自動（新規作成）", "01_Existing" });

            LogAssert.Expect(LogType.Error, new Regex("257.*256"));
            var result = window.RunGenerate(inputFolder);
            Assert.IsNotNull(result);
            Assert.IsFalse(result.Success, "RunGenerate must fail when exceeding 256-frame limit.");
            Assert.IsTrue(File.Exists(Path.GetFullPath(sentinelPath)), "Existing slot content must remain untouched when stopped by frame limit.");
        }

        // === Compression tests: opaque -> DXT1 (even with empty slots), alpha -> BC7, Array PC vs non-PC ===

        [Test]
        public void Compression_SheetAndArray_ApplyExpectedFormatsAndPreserveEmptySlotDxt1()
        {
            var folder = CreateTempAssetFolder();

            // 5 opaque frames -> 4x2 grid (3 empty slots!), MUST still be DXT1
            var opaqueFrames = new Texture2D[5];
            for (var i = 0; i < opaqueFrames.Length; i++)
                opaqueFrames[i] = CreateTrackedTexture(32, 32, alpha: 255);

            var opaqueSheetPath = folder + "/Opaque_Sheet.png";
            var opaqueRes = FlipbookSheetBuilder.Build(opaqueFrames, opaqueSheetPath, 2048);
            Assert.IsNotNull(opaqueRes);
            Assert.IsFalse(opaqueRes.HasAlpha);
            Assert.AreEqual(TextureFormat.DXT1, opaqueRes.ActualFormat);
            var opaqueImported = AssetDatabase.LoadAssetAtPath<Texture2D>(opaqueSheetPath);
            Assert.AreEqual(TextureFormat.DXT1, opaqueImported.format);

            // Transparent frames -> BC7 (or DXT5 fallback)
            var alphaFrames = new[]
            {
                CreateTrackedTexture(32, 32, alpha: 255),
                CreateTrackedTexture(32, 32, alpha: 128),
            };
            var alphaSheetPath = folder + "/Alpha_Sheet.png";
            var alphaRes = FlipbookSheetBuilder.Build(alphaFrames, alphaSheetPath, 2048);
            Assert.IsNotNull(alphaRes);
            Assert.IsTrue(alphaRes.HasAlpha);
            Assert.IsTrue(
                alphaRes.ActualFormat == TextureFormat.BC7 || alphaRes.ActualFormat == TextureFormat.DXT5,
                $"Expected BC7 or DXT5 for transparent sheet, got {alphaRes.ActualFormat}");

            // QualityPriority on opaque -> BC7 (or DXT5 fallback)
            var qualitySheetPath = folder + "/Quality_Sheet.png";
            var qualityRes = FlipbookSheetBuilder.Build(
                opaqueFrames, qualitySheetPath, 2048,
                compressionPreference: CompressionPreference.QualityPriority);
            Assert.IsNotNull(qualityRes);
            Assert.IsTrue(
                qualityRes.ActualFormat == TextureFormat.BC7 || qualityRes.ActualFormat == TextureFormat.DXT5,
                $"Expected BC7 or DXT5 for quality priority sheet, got {qualityRes.ActualFormat}");

            // Texture2DArray: PC Standalone opaque -> DXT1, transparent -> BC7/DXT5, Android -> RGBA32 fallback
            var arrOpaquePath = folder + "/Opaque_Array.asset";
            var arrOpaqueRes = FlipbookArrayBuilder.Build(
                opaqueFrames, arrOpaquePath, 64, 36,
                buildTargetOverride: BuildTarget.StandaloneWindows64);
            Assert.IsNotNull(arrOpaqueRes);
            Assert.IsFalse(arrOpaqueRes.IsUncompressedFallback);
            Assert.AreEqual(TextureFormat.DXT1, arrOpaqueRes.ActualFormat);
            var guidBefore = AssetDatabase.AssetPathToGUID(arrOpaquePath);

            // Overwrite Array -> GUID preserved!
            var arrOpaqueRes2 = FlipbookArrayBuilder.Build(
                opaqueFrames, arrOpaquePath, 64, 36,
                buildTargetOverride: BuildTarget.StandaloneWindows64);
            Assert.IsNotNull(arrOpaqueRes2);
            Assert.AreEqual(guidBefore, AssetDatabase.AssetPathToGUID(arrOpaquePath), "Array GUID must be preserved on overwrite.");

            var arrAlphaPath = folder + "/Alpha_Array.asset";
            var arrAlphaRes = FlipbookArrayBuilder.Build(
                alphaFrames, arrAlphaPath, 64, 36,
                buildTargetOverride: BuildTarget.StandaloneWindows64);
            Assert.IsNotNull(arrAlphaRes);
            Assert.IsTrue(
                arrAlphaRes.ActualFormat == TextureFormat.BC7 || arrAlphaRes.ActualFormat == TextureFormat.DXT5,
                $"Expected BC7 or DXT5 for transparent array, got {arrAlphaRes.ActualFormat}");

            var arrAndroidPath = folder + "/Android_Array.asset";
            var arrAndroidRes = FlipbookArrayBuilder.Build(
                opaqueFrames, arrAndroidPath, 64, 36,
                buildTargetOverride: BuildTarget.Android);
            Assert.IsNotNull(arrAndroidRes);
            Assert.IsTrue(arrAndroidRes.IsUncompressedFallback);
            Assert.AreEqual(TextureFormat.RGBA32, arrAndroidRes.ActualFormat);
        }

        // === 4096 sheet stays 4096 after import ===

        [Test]
        public void SheetBuilder_4096Sheet_Remains4096AfterImport()
        {
            var folder = CreateTempAssetFolder();
            // 64 frames of 512x512 -> 8x8 grid -> 4096x4096 sheet!
            var frames = new Texture2D[64];
            for (var i = 0; i < frames.Length; i++)
                frames[i] = CreateTrackedTexture(16, 16, alpha: 255);

            var sheetPath = folder + "/Sheet4096.png";
            var res = FlipbookSheetBuilder.Build(frames, sheetPath, 4096, 512, 512);
            Assert.IsNotNull(res);
            Assert.AreEqual(4096, res.SheetWidth);
            Assert.AreEqual(4096, res.SheetHeight);

            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(sheetPath);
            Assert.IsNotNull(imported);
            Assert.AreEqual(4096, imported.width, "4096 sheet must not shrink to 2048 on import.");
            Assert.AreEqual(4096, imported.height, "4096 sheet must not shrink to 2048 on import.");
            Assert.AreEqual(TextureFormat.DXT1, imported.format);
        }

        // === Estimate matches actual generated texture bytes ===

        [Test]
        public void EstimateTextureBytes_MatchesActualGeneratedTextures()
        {
            var folder = CreateTempAssetFolder();
            var frames = new Texture2D[5];
            for (var i = 0; i < frames.Length; i++)
                frames[i] = CreateTrackedTexture(32, 18, alpha: 255);

            // 1. Sheet (LilToon style)
            var (cellW, cellH) = FlipbookLayout.CalculateSheetCellSize(32, 18, 256, true, 2048);
            var sheetPath = folder + "/Est_Sheet.png";
            var sheetRes = FlipbookSheetBuilder.Build(frames, sheetPath, 2048, cellW, cellH);
            var sheetTex = AssetDatabase.LoadAssetAtPath<Texture2D>(sheetPath);
            var estSheet = FlipbookGeneratorUtility.EstimateTextureBytes(
                OutputMode.LilToon, frames.Length, 2048, 0, cellW, cellH, sheetRes.ActualFormat);
            var actSheet = FlipbookGeneratorUtility.CalculateActualTextureBytes(sheetTex);
            Assert.AreEqual(actSheet, estSheet, "Estimated sheet bytes must match actual imported texture.");

            // 2. Texture2DArray
            var arrLayout = FlipbookLayout.CalculateArrayLayout(32, 18, 512, true);
            var arrPath = folder + "/Est_Array.asset";
            var arrRes = FlipbookArrayBuilder.Build(
                frames, arrPath, arrLayout.CellWidth, arrLayout.CellHeight,
                buildTargetOverride: BuildTarget.StandaloneWindows64);
            var arrTex = AssetDatabase.LoadAssetAtPath<Texture2DArray>(arrPath);
            var estArr = FlipbookGeneratorUtility.EstimateTextureBytes(
                OutputMode.Texture2DArray, frames.Length, 2048, 0,
                arrLayout.CellWidth, arrLayout.CellHeight, arrRes.ActualFormat);
            var actArr = FlipbookGeneratorUtility.CalculateActualTextureBytes(arrTex);
            Assert.AreEqual(actArr, estArr, "Estimated array bytes must match actual generated Texture2DArray.");
        }

        // === PNG sequence 640x360 -> exact 16:9 quad scale using source dimensions ===

        [Test]
        public void PngSequence_640x360_Produces16by9QuadUsingSourceDimensions()
        {
            var inputFolder = CreateTempAssetFolder();
            var outputRoot = CreateTempAssetFolder();
            WriteSolidPng(inputFolder + "/frame_01.png", 640, 360);
            WriteSolidPng(inputFolder + "/frame_02.png", 640, 360);
            AssetDatabase.Refresh();

            var loaded = FlipbookFrameLoader.LoadAll(inputFolder);
            Assert.AreEqual(2, loaded.Length);

            var (srcW, srcH) = FlipbookFileUtility.GetSourceDimensions(loaded[0]);
            Assert.AreEqual(640, srcW, "Must read original source PNG width before NPOT import scaling.");
            Assert.AreEqual(360, srcH, "Must read original source PNG height before NPOT import scaling.");

            var window = ScriptableObject.CreateInstance<FlipbookMaterialGeneratorWindow>();
            _cleanupObjects.Add(window);
            SetPrivateField(window, "_outputMode", OutputMode.MultiPageSequence);
            SetPrivateField(window, "_outputFolderMode", OutputFolderMode.Custom);
            SetPrivateField(window, "_outputFolder", AssetDatabase.LoadAssetAtPath<DefaultAsset>(outputRoot));
            SetPrivateField(window, "_outputName", "Wide16x9");
            SetPrivateField(window, "_generatePrefab", true);
            SetPrivateField(window, "_enableMergeAnimator", false);
            SetPrivateField(window, "_enableObjectToggle", false);
            SetPrivateField(window, "_aspectRatioMode", AspectRatioMode.KeepAspect);

            var result = window.RunGenerate(inputFolder);
            Assert.IsNotNull(result);
            Assert.IsTrue(result.Success);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(result.PingAssetPath);
            Assert.IsNotNull(prefab);
            var quadTransform = prefab.transform.Find("Pages/Page1/Quad");
            Assert.IsNotNull(quadTransform);
            Assert.AreEqual(1f, quadTransform.localScale.x, 1e-4f);
            Assert.AreEqual(360f / 640f, quadTransform.localScale.y, 1e-4f);

            // Also verify EditorOnly DirectionGuide exists and matches 16:9
            var guide = prefab.transform.Find(FlipbookConstants.DirectionGuideObjectName);
            Assert.IsNotNull(guide);
            Assert.AreEqual(FlipbookConstants.EditorOnlyTag, guide.tag);
            var front = guide.Find(FlipbookConstants.DirectionGuideFrontName);
            var back = guide.Find(FlipbookConstants.DirectionGuideBackName);
            Assert.IsNotNull(front);
            Assert.IsNotNull(back);
            Assert.AreEqual(1f, front.localScale.x, 1e-4f);
            Assert.AreEqual(0.5625f, front.localScale.y, 1e-4f);
            Assert.Less(front.localPosition.z, 0f);
            Assert.Greater(back.localPosition.z, 0f);
            var frontMat = front.GetComponent<MeshRenderer>().sharedMaterial;
            var backMat = back.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.IsNotNull(frontMat);
            Assert.IsNotNull(backMat);
            Assert.AreEqual("Unlit/Transparent", frontMat.shader.name);
            Assert.AreEqual("Unlit/Transparent", backMat.shader.name);
            Assert.IsNotNull(frontMat.mainTexture, "DirectionGuideFront texture reference must resolve.");
            Assert.IsNotNull(backMat.mainTexture, "DirectionGuideBack texture reference must resolve.");
        }

        // === Overwrite slot preserves Scene instance position, rotation, and scale ===

        [Test]
        public void OverwriteSlot_PreservesSceneInstancePositionRotationAndScale()
        {
            var inputFolder = CreateTempAssetFolder();
            var outputRoot = CreateTempAssetFolder();
            WriteSolidPng(inputFolder + "/frame_01.png", 64, 64);
            WriteSolidPng(inputFolder + "/frame_02.png", 64, 64);
            AssetDatabase.Refresh();

            var window = ScriptableObject.CreateInstance<FlipbookMaterialGeneratorWindow>();
            _cleanupObjects.Add(window);
            SetPrivateField(window, "_outputMode", OutputMode.MultiPageSequence);
            SetPrivateField(window, "_outputFolderMode", OutputFolderMode.Custom);
            SetPrivateField(window, "_outputFolder", AssetDatabase.LoadAssetAtPath<DefaultAsset>(outputRoot));
            SetPrivateField(window, "_outputName", "KeepPos");
            SetPrivateField(window, "_generatePrefab", true);
            SetPrivateField(window, "_enableMergeAnimator", false);
            SetPrivateField(window, "_enableObjectToggle", false);

            var first = window.RunGenerate(inputFolder);
            Assert.IsNotNull(first);
            Assert.IsTrue(first.Success);
            var prefabPath = first.PingAssetPath;
            var guidBefore = AssetDatabase.AssetPathToGUID(prefabPath);

            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefabAsset);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset);
            _cleanupObjects.Add(instance);

            var expectedPos = new Vector3(1.25f, 2.5f, -3.75f);
            var expectedRot = Quaternion.Euler(10f, 180f, 5f);
            var expectedScale = new Vector3(2f, 2.5f, 1.5f);
            instance.transform.position = expectedPos;
            instance.transform.rotation = expectedRot;
            instance.transform.localScale = expectedScale;

            // Select the existing slot (index 1) and overwrite
            SetPrivateField(window, "_slotIndex", 1);
            var second = window.RunGenerate(inputFolder);
            Assert.IsNotNull(second);
            Assert.IsTrue(second.Success);

            Assert.AreEqual(guidBefore, AssetDatabase.AssetPathToGUID(prefabPath), "Prefab GUID must not change on slot overwrite.");
            Assert.IsTrue(instance != null, "Scene instance must remain valid.");
            Assert.IsFalse(PrefabUtility.IsPrefabAssetMissing(instance), "Prefab link must not break on overwrite.");
            Assert.AreEqual(expectedPos.x, instance.transform.position.x, 1e-4f);
            Assert.AreEqual(expectedPos.y, instance.transform.position.y, 1e-4f);
            Assert.AreEqual(expectedPos.z, instance.transform.position.z, 1e-4f);
            Assert.AreEqual(expectedScale.x, instance.transform.localScale.x, 1e-4f);
            Assert.AreEqual(expectedScale.y, instance.transform.localScale.y, 1e-4f);
            Assert.AreEqual(expectedScale.z, instance.transform.localScale.z, 1e-4f);
            Assert.Less(Quaternion.Angle(expectedRot, instance.transform.rotation), 0.1f);
        }

        // === Video codec & transparency detection (VP9, VP8, GIF, opaque, missing decoder) ===

        [Test]
        public void VideoConverter_BuildExtractionPlan_HandlesVp9Vp8GifOpaqueAndMissingDecoder()
        {
            Assert.IsTrue(FlipbookVideoConverter.IsVideoFile("Assets/sample.gif"));
            Assert.IsTrue(FlipbookVideoConverter.IsVideoFile("Assets/sample.webm"));

            // 1. Transparent VP9 WebM
            var vp9Json = @"{ ""streams"": [{ ""codec_name"": ""vp9"", ""width"": 640, ""height"": 360, ""pix_fmt"": ""yuv420p"", ""r_frame_rate"": ""30/1"", ""tags"": { ""alpha_mode"": ""1"" } }], ""format"": { ""duration"": ""2.0"" } }";
            var vp9Info = FlipbookVideoConverter.ParseProbeOutput(vp9Json);
            Assert.AreEqual("vp9", vp9Info.CodecName);
            Assert.IsTrue(vp9Info.HasAlphaModeTag);
            Assert.IsTrue(vp9Info.HasPotentialAlpha);

            var vp9Ok = FlipbookVideoConverter.BuildExtractionPlan(vp9Info, "test.webm", 12f, 512, d => d == "libvpx-vp9");
            Assert.IsTrue(vp9Ok.CanProceed);
            Assert.AreEqual("libvpx-vp9", vp9Ok.InputDecoder);
            StringAssert.Contains("libvpx-vp9", vp9Ok.CacheModeTag);
            StringAssert.Contains("format=rgba", vp9Ok.VideoFilter);

            var vp9Missing = FlipbookVideoConverter.BuildExtractionPlan(vp9Info, "test.webm", 12f, 512, _ => false);
            Assert.IsFalse(vp9Missing.CanProceed, "Must refuse silent opaque fallback when libvpx-vp9 is missing.");
            StringAssert.Contains("libvpx-vp9", vp9Missing.ErrorMessage);

            // 2. Transparent VP8 WebM
            var vp8Json = @"{ ""streams"": [{ ""codec_name"": ""vp8"", ""width"": 640, ""height"": 360, ""pix_fmt"": ""yuv420p"", ""r_frame_rate"": ""25/1"", ""tags"": { ""alpha_mode"": ""1"" } }], ""format"": { ""duration"": ""1.5"" } }";
            var vp8Info = FlipbookVideoConverter.ParseProbeOutput(vp8Json);
            var vp8Ok = FlipbookVideoConverter.BuildExtractionPlan(vp8Info, "test.webm", 12f, 512, d => d == "libvpx");
            Assert.IsTrue(vp8Ok.CanProceed);
            Assert.AreEqual("libvpx", vp8Ok.InputDecoder);
            StringAssert.Contains("libvpx", vp8Ok.CacheModeTag);
            Assert.AreNotEqual(vp9Ok.CacheModeTag, vp8Ok.CacheModeTag);

            var vp8Missing = FlipbookVideoConverter.BuildExtractionPlan(vp8Info, "test.webm", 12f, 512, _ => false);
            Assert.IsFalse(vp8Missing.CanProceed, "Must refuse silent opaque fallback when libvpx is missing.");
            StringAssert.Contains("libvpx", vp8Missing.ErrorMessage);

            // 3. Animated GIF
            var gifJson = @"{ ""streams"": [{ ""codec_name"": ""gif"", ""width"": 320, ""height"": 180, ""pix_fmt"": ""bgra"", ""r_frame_rate"": ""10/1"", ""nb_frames"": ""20"" }], ""format"": {} }";
            var gifInfo = FlipbookVideoConverter.ParseProbeOutput(gifJson);
            Assert.IsTrue(gifInfo.IsGif);
            Assert.IsTrue(gifInfo.HasPotentialAlpha);
            Assert.AreEqual(2f, gifInfo.Duration, 1e-3f);

            var gifPlan = FlipbookVideoConverter.BuildExtractionPlan(gifInfo, "anim.gif", 10f, 512, _ => false);
            Assert.IsTrue(gifPlan.CanProceed);
            Assert.IsNull(gifPlan.InputDecoder);
            StringAssert.Contains("gif", gifPlan.CacheModeTag);
            StringAssert.Contains("format=rgba", gifPlan.VideoFilter);

            // 4. Opaque MP4 / Opaque WebM
            var mp4Json = @"{ ""streams"": [{ ""codec_name"": ""h264"", ""width"": 1280, ""height"": 720, ""pix_fmt"": ""yuv420p"", ""r_frame_rate"": ""30/1"" }], ""format"": { ""duration"": ""3.0"" } }";
            var mp4Info = FlipbookVideoConverter.ParseProbeOutput(mp4Json);
            Assert.IsFalse(mp4Info.HasPotentialAlpha);

            var mp4Plan = FlipbookVideoConverter.BuildExtractionPlan(mp4Info, "clip.mp4", 10f, 512, _ => false);
            Assert.IsTrue(mp4Plan.CanProceed);
            Assert.IsNull(mp4Plan.InputDecoder);
            Assert.AreEqual("v2|default", mp4Plan.CacheModeTag);
        }

        // === NDMF Texture Memory Scanner (30MB threshold, dedup, EditorOnly skip) ===

        [Test]
        public void MemoryScanner_Enforces30MbThreshold_DeduplicatesAndIgnoresEditorOnly()
        {
            Assert.AreEqual(30L * 1024L * 1024L, FlipbookTextureMemoryScanner.DefaultReportThresholdBytes);

            var avatarRoot = new GameObject("TestAvatar");
            _cleanupObjects.Add(avatarRoot);

            var shader = Shader.Find("Sebanne/FlipbookSequenceShader");
            Assert.IsNotNull(shader, "Sebanne/FlipbookSequenceShader must be available.");

            // Create a 1024x1024 RGBA32 texture = 4 MB (no mips)
            var tex4Mb = new Texture2D(1024, 1024, TextureFormat.RGBA32, false, false);
            _cleanupObjects.Add(tex4Mb);

            var mat = new Material(shader);
            mat.SetTexture("_MainTex", tex4Mb);
            _cleanupObjects.Add(mat);

            // Two renderers sharing the same texture -> counted ONCE (4 MB)
            var q1 = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q1.transform.SetParent(avatarRoot.transform, false);
            q1.GetComponent<MeshRenderer>().sharedMaterial = mat;
            var q2 = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q2.transform.SetParent(avatarRoot.transform, false);
            q2.GetComponent<MeshRenderer>().sharedMaterial = mat;

            // EditorOnly renderer with huge texture -> ignored
            var editorOnly = GameObject.CreatePrimitive(PrimitiveType.Quad);
            editorOnly.tag = FlipbookConstants.EditorOnlyTag;
            editorOnly.transform.SetParent(avatarRoot.transform, false);
            var hugeTex = new Texture2D(2048, 2048, TextureFormat.RGBA32, false, false);
            _cleanupObjects.Add(hugeTex);
            var hugeMat = new Material(shader);
            hugeMat.SetTexture("_MainTex", hugeTex);
            _cleanupObjects.Add(hugeMat);
            editorOnly.GetComponent<MeshRenderer>().sharedMaterial = hugeMat;

            var underScan = FlipbookTextureMemoryScanner.ScanAvatar(avatarRoot);
            Assert.AreEqual(1, underScan.TextureCount, "Shared texture counted once; EditorOnly skipped.");
            Assert.AreEqual(4L * 1024L * 1024L, underScan.TotalBytes);
            Assert.IsFalse(underScan.ExceedsThreshold, "4 MB must not exceed 30 MB threshold.");

            // Add 8 unique 4MB textures (= 32 MB + 4 MB = 36 MB > 30 MB)
            for (var i = 0; i < 8; i++)
            {
                var extraTex = new Texture2D(1024, 1024, TextureFormat.RGBA32, false, false);
                extraTex.name = $"Extra_{i}";
                _cleanupObjects.Add(extraTex);
                var extraMat = new Material(shader);
                extraMat.SetTexture("_MainTex", extraTex);
                _cleanupObjects.Add(extraMat);
                var obj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                obj.transform.SetParent(avatarRoot.transform, false);
                obj.GetComponent<MeshRenderer>().sharedMaterial = extraMat;
            }

            var overScan = FlipbookTextureMemoryScanner.ScanAvatar(avatarRoot);
            Assert.AreEqual(9, overScan.TextureCount);
            Assert.AreEqual(36L * 1024L * 1024L, overScan.TotalBytes);
            Assert.IsTrue(overScan.ExceedsThreshold, "36 MB must exceed 30 MB threshold.");
            StringAssert.Contains("30 MB", overScan.BuildReportTitle());
            StringAssert.Contains("RGBA32", overScan.BuildReportDetails());
        }

        // === Real FFmpeg end-to-end transparency preservation test (VP9, VP8, GIF, MP4) ===

        [Test]
        public void VideoConverter_ExtractFrames_PreservesAlphaForVp9Vp8AndGif()
        {
            if (!FlipbookVideoConverter.IsFFmpegAvailable())
                Assert.Ignore("FFmpeg is not installed on this machine.");

            var tempDir = Path.Combine(Path.GetTempPath(), "FlipbookVideoTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var vp9Path = Path.Combine(tempDir, "alpha_vp9.webm");
                var vp8Path = Path.Combine(tempDir, "alpha_vp8.webm");
                var gifPath = Path.Combine(tempDir, "alpha.gif");
                var mp4Path = Path.Combine(tempDir, "opaque.mp4");

                Assert.IsTrue(RunFfmpeg($"-y -hide_banner -loglevel error -f lavfi -i \"color=c=red@0.5:s=64x36:d=0.4,format=yuva420p\" -c:v libvpx-vp9 -pix_fmt yuva420p \"{vp9Path}\""));
                Assert.IsTrue(RunFfmpeg($"-y -hide_banner -loglevel error -f lavfi -i \"color=c=green@0.5:s=64x36:d=0.4,format=yuva420p\" -c:v libvpx -auto-alt-ref 0 -pix_fmt yuva420p \"{vp8Path}\""));
                Assert.IsTrue(RunFfmpeg($"-y -hide_banner -loglevel error -f lavfi -i \"color=c=blue@0.0:s=64x36:d=0.4,format=rgba\" -vf \"split[s0][s1];[s0]palettegen=reserve_transparent=1[p];[s1][p]paletteuse\" \"{gifPath}\""));
                Assert.IsTrue(RunFfmpeg($"-y -hide_banner -loglevel error -f lavfi -i \"color=c=yellow:s=64x36:d=0.4\" -c:v libx264 -pix_fmt yuv420p \"{mp4Path}\""));

                VerifyExtractedAlpha(vp9Path, expectAlpha: true, "VP9 transparent WebM");
                VerifyExtractedAlpha(vp8Path, expectAlpha: true, "VP8 transparent WebM");
                VerifyExtractedAlpha(gifPath, expectAlpha: true, "Transparent GIF");
                VerifyExtractedAlpha(mp4Path, expectAlpha: false, "Opaque MP4");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static bool RunFfmpeg(string args)
        {
            var psi = new ProcessStartInfo("ffmpeg", args)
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
                proc.WaitForExit(30000);
                return proc.ExitCode == 0;
            }
        }

        private static void VerifyExtractedAlpha(string path, bool expectAlpha, string label)
        {
            var info = FlipbookVideoConverter.Probe(path);
            Assert.IsNotNull(info, $"{label}: Probe failed.");
            var frames = FlipbookVideoConverter.ExtractFrames(path, 5f, 64, 0f, 0f, out var err, info);
            try
            {
                Assert.IsNull(err, $"{label}: ExtractFrames error: {err}");
                Assert.Greater(frames.Length, 0, $"{label}: Expected extracted frames.");
                Assert.AreEqual(expectAlpha, FlipbookFileUtility.HasTransparency(frames), $"{label}: Transparency mismatch.");
            }
            finally
            {
                foreach (var f in frames)
                    if (f != null) UnityEngine.Object.DestroyImmediate(f);
            }
        }

        // === sRGB / Linear color space brightness preservation ===

        [Test]
        public void MakeReadable_PreservesMidGrayBrightness()
        {
            var src = new Texture2D(16, 16, TextureFormat.RGBA32, false, false);
            _cleanupObjects.Add(src);
            var mid = new Color32(128, 128, 128, 255);
            var pixels = new Color32[16 * 16];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = mid;
            src.SetPixels32(pixels);
            src.Apply();

            var copy = FlipbookFileUtility.MakeReadable(src, 16, 16);
            _cleanupObjects.Add(copy);
            var sampled = copy.GetPixels32()[0];
            Assert.LessOrEqual(Math.Abs(sampled.r - 128), 2, $"Expected ~128 without gamma shift, got {sampled.r} (colorSpace={QualitySettings.activeColorSpace})");
            Assert.LessOrEqual(Math.Abs(sampled.g - 128), 2);
            Assert.LessOrEqual(Math.Abs(sampled.b - 128), 2);
        }
    }
}
