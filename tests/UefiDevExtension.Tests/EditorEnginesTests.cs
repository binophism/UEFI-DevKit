using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UefiDevExtension.Classifier;
using UefiDevExtension.Editor;

namespace UefiDevExtension.Tests
{
    [TestClass]
    public class EditorEnginesTests
    {
        [TestMethod]
        public void ClassifierEngine_HandlesUniDirectivesStringsAndCommentsProperly()
        {
            bool inBlock = false;
            var uniTokens = UefiClassifierEngine.TokenizeLine(
                "#string STR_HELLO #language en-US \"Hello # world\" // trailing",
                "edk2-uni",
                ref inBlock);

            Assert.IsFalse(inBlock);
            Assert.IsTrue(uniTokens.Any(t => t.Kind == UefiTokenKind.Directive));
            Assert.IsTrue(uniTokens.Any(t => t.Kind == UefiTokenKind.String));
            Assert.IsTrue(uniTokens.Any(t => t.Kind == UefiTokenKind.Comment));
            // #string must NOT be classified as a comment
            Assert.AreEqual(UefiTokenKind.Directive, uniTokens[0].Kind);
        }

        [TestMethod]
        public void ClassifierEngine_RecognizesInfMacrosPcdsGuidsAndMultilineAslComments()
        {
            bool inBlock = false;
            var dscTokens = UefiClassifierEngine.TokenizeLine(
                "  gEfiMdePkgTokenSpaceGuid.PcdDebugPropertyMask|0x2F # $(OUTPUT_DIRECTORY)",
                "edk2-dsc",
                ref inBlock);

            Assert.IsTrue(dscTokens.Any(t => t.Kind == UefiTokenKind.Pcd));
            Assert.IsTrue(dscTokens.Any(t => t.Kind == UefiTokenKind.Number));
            Assert.IsTrue(dscTokens.Any(t => t.Kind == UefiTokenKind.Comment));

            var macroTokens = UefiClassifierEngine.TokenizeLine(
                "  PE32 PE32 $(INF_OUTPUT)/$(MODULE_NAME).efi",
                "edk2-fdf",
                ref inBlock);
            Assert.AreEqual(2, macroTokens.Count(t => t.Kind == UefiTokenKind.Macro));

            // Multiline block comment in ASL
            var aslLine1 = UefiClassifierEngine.TokenizeLine("  /* start of comment", "uefi-asl", ref inBlock);
            Assert.IsTrue(inBlock);
            Assert.AreEqual(UefiTokenKind.Comment, aslLine1[0].Kind);

            var aslLine2 = UefiClassifierEngine.TokenizeLine("     end */ Device (PCI0) {", "uefi-asl", ref inBlock);
            Assert.IsFalse(inBlock);
            Assert.AreEqual(UefiTokenKind.Comment, aslLine2[0].Kind);
            Assert.IsTrue(aslLine2.Any(t => t.Kind == UefiTokenKind.Keyword));

            // Strings containing # or // must not be broken into comments
            const string sampleLine = "  Name = \"http://example.com/#frag\" # real comment";
            var strWithMarkers = UefiClassifierEngine.TokenizeLine(
                sampleLine,
                "edk2-inf",
                ref inBlock);
            Assert.AreEqual(1, strWithMarkers.Count(t => t.Kind == UefiTokenKind.String));
            Assert.AreEqual(1, strWithMarkers.Count(t => t.Kind == UefiTokenKind.Comment));
            Assert.AreEqual(sampleLine.IndexOf("# real"), strWithMarkers.First(t => t.Kind == UefiTokenKind.Comment).Start);
        }

        [TestMethod]
        public void OutliningEngine_FoldsIniSectionsAndAslBlocks()
        {
            var dscLines = new[]
            {
                "[Defines]",
                "  PLATFORM_NAME = Test",
                "  PLATFORM_VERSION = 1.0",
                "",
                "[Components]",
                "  MdeModulePkg/Logo/Logo.inf"
            };

            var dscRegions = UefiOutliningEngine.FindRegions(dscLines, "edk2-dsc");
            Assert.AreEqual(2, dscRegions.Count);
            Assert.AreEqual(0, dscRegions[0].StartLine);
            Assert.AreEqual(2, dscRegions[0].EndLine);
            Assert.AreEqual(4, dscRegions[1].StartLine);
            Assert.AreEqual(5, dscRegions[1].EndLine);

            var aslLines = new[]
            {
                "DefinitionBlock (\"Dsdt.aml\", \"DSDT\", 2, \"A\", \"B\", 1)",
                "{",
                "  Device (DEV0)",
                "  {",
                "    Name (_UID, Zero)",
                "  }",
                "}"
            };

            var aslRegions = UefiOutliningEngine.FindRegions(aslLines, "uefi-asl");
            Assert.AreEqual(2, aslRegions.Count);
        }

        [TestMethod]
        public void CatalogDocs_ResolvesQualifiedSectionAndKeyword()
        {
            Assert.IsTrue(Edk2CatalogDocs.TryGetSectionDoc("[LibraryClasses.X64.DXE_DRIVER]", out string secTitle, out _));
            Assert.IsTrue(secTitle.Contains("[LibraryClasses]"));

            Assert.IsTrue(Edk2CatalogDocs.TryGetKeywordDoc("DXE_RUNTIME_DRIVER", out string kwTitle, out _));
            Assert.IsTrue(kwTitle.Contains("DXE_RUNTIME_DRIVER"));
        }
    }
}
