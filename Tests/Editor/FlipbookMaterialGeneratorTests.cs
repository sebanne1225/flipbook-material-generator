using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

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

        private Texture2D CreateTrackedTexture(int width = 8, int height = 8)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 128, 64, 255);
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

        private static void WriteSolidPng(string assetPath, int size = 16)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[size * size];
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(64, 200, 255, 255);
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
            Assert.AreEqual((4, 3), FlipbookSheetBuilder.CalculateGrid(10));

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
            // Texture2DArray: 10 frames * 256 * 256 * 1 byte(DXT5) = 655,360
            Assert.AreEqual(
                655360L,
                FlipbookGeneratorUtility.EstimateTextureBytes(OutputMode.Texture2DArray, 10, 2048, 64));

            // LilToon: 4 frames -> 2x2 grid -> 512x512 * 1 = 262,144
            Assert.AreEqual(
                262144L,
                FlipbookGeneratorUtility.EstimateTextureBytes(OutputMode.LilToon, 4, 2048, 64));

            // MultiPageSequence: 65 frames, fpp=64 -> 2 pages * (8*256)^2 = 8,388,608
            Assert.AreEqual(
                8388608L,
                FlipbookGeneratorUtility.EstimateTextureBytes(OutputMode.MultiPageSequence, 65, 2048, 64));

            Assert.AreEqual(12f, FlipbookGeneratorUtility.CalculateFps(120, 0, 10f), 1e-4f);
            Assert.AreEqual(2f, FlipbookGeneratorUtility.CalculateFps(120, 1, 0f), 1e-4f);
            Assert.AreEqual(0f, FlipbookGeneratorUtility.CalculateFps(120, 0, 0f), 1e-4f);
            Assert.AreEqual(0.1f, FlipbookGeneratorUtility.ClampFps(0f), 1e-4f);
            Assert.AreEqual(15, FlipbookGeneratorUtility.EstimateFrameCount(1.5f, 10f));
            Assert.AreEqual("2 ページ (64f + 6f)", FlipbookGeneratorUtility.BuildSplitPreview(70, 64));
        }
    }
}
