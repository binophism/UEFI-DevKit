using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace UefiDevExtension.Classifier
{
    public static class UefiClassificationDefinitions
    {
        public const string SectionHeaderClassification = "uefi.section";
        public const string GuidClassification = "uefi.guid";
        public const string MacroClassification = "uefi.macro";
        public const string PcdClassification = "uefi.pcd";
        public const string DirectiveClassification = "uefi.directive";

        [Export(typeof(ClassificationTypeDefinition))]
        [Name(SectionHeaderClassification)]
        public static ClassificationTypeDefinition? SectionClassificationDefinition;

        [Export(typeof(ClassificationTypeDefinition))]
        [Name(GuidClassification)]
        public static ClassificationTypeDefinition? GuidClassificationDefinition;

        [Export(typeof(ClassificationTypeDefinition))]
        [Name(MacroClassification)]
        public static ClassificationTypeDefinition? MacroClassificationDefinition;

        [Export(typeof(ClassificationTypeDefinition))]
        [Name(PcdClassification)]
        public static ClassificationTypeDefinition? PcdClassificationDefinition;

        [Export(typeof(ClassificationTypeDefinition))]
        [Name(DirectiveClassification)]
        public static ClassificationTypeDefinition? DirectiveClassificationDefinition;

        [Export(typeof(EditorFormatDefinition))]
        [ClassificationType(ClassificationTypeNames = SectionHeaderClassification)]
        [Name(SectionHeaderClassification)]
        [UserVisible(true)]
        [Order(After = Priority.High)]
        public sealed class UefiSectionFormat : ClassificationFormatDefinition
        {
            public UefiSectionFormat()
            {
                DisplayName = "UEFI Section Header [ ... ]";
                ForegroundColor = Color.FromRgb(43, 145, 175);
                IsBold = true;
            }
        }

        [Export(typeof(EditorFormatDefinition))]
        [ClassificationType(ClassificationTypeNames = GuidClassification)]
        [Name(GuidClassification)]
        [UserVisible(true)]
        [Order(After = Priority.High)]
        public sealed class UefiGuidFormat : ClassificationFormatDefinition
        {
            public UefiGuidFormat()
            {
                DisplayName = "UEFI GUID";
                ForegroundColor = Color.FromRgb(180, 100, 220);
            }
        }

        [Export(typeof(EditorFormatDefinition))]
        [ClassificationType(ClassificationTypeNames = MacroClassification)]
        [Name(MacroClassification)]
        [UserVisible(true)]
        [Order(After = Priority.High)]
        public sealed class UefiMacroFormat : ClassificationFormatDefinition
        {
            public UefiMacroFormat()
            {
                DisplayName = "UEFI Build Macro $(...)";
                ForegroundColor = Color.FromRgb(215, 140, 60);
            }
        }

        [Export(typeof(EditorFormatDefinition))]
        [ClassificationType(ClassificationTypeNames = PcdClassification)]
        [Name(PcdClassification)]
        [UserVisible(true)]
        [Order(After = Priority.High)]
        public sealed class UefiPcdFormat : ClassificationFormatDefinition
        {
            public UefiPcdFormat()
            {
                DisplayName = "UEFI PCD Reference";
                ForegroundColor = Color.FromRgb(78, 201, 176);
            }
        }

        [Export(typeof(EditorFormatDefinition))]
        [ClassificationType(ClassificationTypeNames = DirectiveClassification)]
        [Name(DirectiveClassification)]
        [UserVisible(true)]
        [Order(After = Priority.High)]
        public sealed class UefiDirectiveFormat : ClassificationFormatDefinition
        {
            public UefiDirectiveFormat()
            {
                DisplayName = "UEFI Directive (#string / !include)";
                ForegroundColor = Color.FromRgb(155, 155, 220);
                IsBold = true;
            }
        }
    }
}
