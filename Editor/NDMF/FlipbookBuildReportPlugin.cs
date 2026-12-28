using System.Collections.Generic;
using nadena.dev.ndmf;
using nadena.dev.ndmf.fluent;
using UnityEngine;

[assembly: ExportsPlugin(typeof(Sebanne.FlipbookMaterialGenerator.Editor.NDMF.FlipbookBuildReportPlugin))]

namespace Sebanne.FlipbookMaterialGenerator.Editor.NDMF
{
    /// <summary>
    /// Reports total actual Flipbook texture memory in the NDMF Console ONLY when it exceeds 30 MB,
    /// avoiding unnecessary popup windows during normal avatar iteration.
    /// Runs in Transforming after Modular Avatar and before Optimizing (texture atlasing / compression tools).
    /// </summary>
    internal sealed class FlipbookBuildReportPlugin : Plugin<FlipbookBuildReportPlugin>
    {
        public override string QualifiedName => "com.sebanne.flipbook-material-generator.build-report";

        public override string DisplayName => "Flipbook Material Generator";

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .Run("Flipbook Texture Memory Report", RunMemoryReport);
        }

        internal static void RunMemoryReport(BuildContext context)
        {
            if (context == null || context.AvatarRootObject == null) return;

            var scan = FlipbookTextureMemoryScanner.ScanAvatar(
                context.AvatarRootObject,
                FlipbookTextureMemoryScanner.DefaultReportThresholdBytes);

            if (scan.TextureCount == 0) return;

            // Stay silent at or below 30 MB so NDMF Console does not auto-open on every build.
            if (!scan.ExceedsThreshold) return;

            var error = new FlipbookNdmfConsoleError(
                ErrorSeverity.Information,
                scan.BuildReportTitle(),
                scan.BuildReportDetails());

            var attachedObjects = new HashSet<GameObject>();
            for (var i = 0; i < scan.Entries.Count; i++)
            {
                var sourceObj = scan.Entries[i].SourceObject;
                if (sourceObj != null && attachedObjects.Add(sourceObj))
                {
                    error.AddReference(ObjectRegistry.GetReference(sourceObj));
                }
            }

            ErrorReport.ReportError(error);
        }
    }
}
