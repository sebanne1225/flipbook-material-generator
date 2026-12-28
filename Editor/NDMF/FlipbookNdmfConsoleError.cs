using System;
using System.Collections.Generic;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;

namespace Sebanne.FlipbookMaterialGenerator.Editor.NDMF
{
    /// <summary>
    /// SimpleError subclass that bypasses localization key lookup to display Japanese text directly
    /// in the NDMF Console window.
    /// </summary>
    internal sealed class FlipbookNdmfConsoleError : SimpleError
    {
        private static readonly Localizer EmptyLocalizer =
            new Localizer("en-US", () => new List<(string, Func<string, string>)>());

        private readonly ErrorSeverity _severity;
        private readonly string _title;
        private readonly string _details;

        internal FlipbookNdmfConsoleError(ErrorSeverity severity, string title, string details)
        {
            _severity = severity;
            _title = title ?? string.Empty;
            _details = details;
        }

        public override Localizer Localizer => EmptyLocalizer;

        public override string TitleKey => "flipbook.ndmf.memory-report";

        public override ErrorSeverity Severity => _severity;

        public override string FormatTitle() => _title;

        public override string FormatDetails() => string.IsNullOrEmpty(_details) ? null : _details;

        public override string FormatHint() => null;
    }
}
