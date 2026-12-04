using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UefiDevExtension.Services;

namespace UefiDevExtension.Tests
{
    [TestClass]
    public class Edk2WorkspaceParserTests
    {
        private string _tempDir = string.Empty;

        [TestInitialize]
        public void Setup()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "uefi_ws_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        [TestMethod]
        public void ParseDsc_ParsesDefinesIncludesAndComponents()
        {
            Directory.CreateDirectory(Path.Combine(_tempDir, "MyPkg", "App"));
            Directory.CreateDirectory(Path.Combine(_tempDir, "MyPkg", "Driver"));
            Directory.CreateDirectory(Path.Combine(_tempDir, "MdePkg", "Include", "Library"));

            string incFile = Path.Combine(_tempDir, "MyPkg", "Common.dsc.inc");
            File.WriteAllText(incFile,
                "[Components]\n" +
                "  MyPkg/Driver/MyDriver.inf {\n" +
                "    <LibraryClasses>\n" +
                "      DebugLib|MdePkg/Library/BaseDebugLibNull/BaseDebugLibNull.inf\n" +
                "  }\n");

            string appInf = Path.Combine(_tempDir, "MyPkg", "App", "MyApp.inf");
            File.WriteAllText(appInf,
                "[Defines]\n" +
                "  BASE_NAME = MyApp\n" +
                "  MODULE_TYPE = UEFI_APPLICATION\n" +
                "[Sources]\n" +
                "  MyApp.c\n");
            string appC = Path.Combine(_tempDir, "MyPkg", "App", "MyApp.c");
            File.WriteAllText(appC, "void main() {}");

            string drvInf = Path.Combine(_tempDir, "MyPkg", "Driver", "MyDriver.inf");
            File.WriteAllText(drvInf, "[Defines]\n  BASE_NAME = MyDriver\n  MODULE_TYPE = DXE_DRIVER\n");

            string dscFile = Path.Combine(_tempDir, "MyPkg", "Platform.dsc");
            File.WriteAllText(dscFile,
                "[Defines]\n" +
                "  PLATFORM_NAME = TestPlat\n" +
                "  OUTPUT_DIRECTORY = Build/TestPlat\n" +
                "  SUPPORTED_ARCHITECTURES = X64|IA32\n" +
                "  FLASH_DEFINITION = MyPkg/Platform.fdf\n" +
                "!include MyPkg/Common.dsc.inc\n" +
                "[Components]\n" +
                "  MyPkg/App/MyApp.inf\n" +
                "  MyPkg/Missing/Missing.inf\n");

            Edk2DscModel model = Edk2WorkspaceParser.ParseDsc(dscFile, _tempDir, null);

            Assert.AreEqual("TestPlat", model.PlatformName);
            Assert.AreEqual("Build/TestPlat", model.OutputDirectory);
            Assert.AreEqual("X64|IA32", model.SupportedArchitectures);
            Assert.AreEqual(1, model.Includes.Count);
            Assert.IsTrue(model.Includes[0].Exists);
            Assert.AreEqual(3, model.Components.Count); // MyDriver (from include), MyApp, Missing (nested BaseDebugLibNull ignored!)
            Assert.IsTrue(model.Components[0].Exists);
            Assert.AreEqual("MyDriver", model.Components[0].DisplayName);
            Assert.AreEqual("MyApp", model.Components[1].DisplayName);
            Assert.IsFalse(model.Components[2].Exists);

            // Owning INF lookup from C source file
            Assert.AreEqual(Path.GetFullPath(appInf), Edk2WorkspaceParser.FindOwningInf(appC));
            Assert.IsTrue(Edk2WorkspaceParser.ParseInf(drvInf).IsDriver);
            Assert.IsFalse(Edk2WorkspaceParser.ParseInf(appInf).IsDriver);
        }

        [TestMethod]
        public void ExtractAndResolvePath_HandlesDirectivesAndHeaders()
        {
            Directory.CreateDirectory(Path.Combine(_tempDir, "MdePkg", "Include", "Library"));
            string uefiLibH = Path.Combine(_tempDir, "MdePkg", "Include", "Library", "UefiLib.h");
            File.WriteAllText(uefiLibH, "// header");

            string? extractedInclude = Edk2WorkspaceParser.ExtractPathFromLine("#include <Library/UefiLib.h>", 12);
            Assert.AreEqual("Library/UefiLib.h", extractedInclude);
            Assert.AreEqual(Path.GetFullPath(uefiLibH), Edk2WorkspaceParser.ResolveEdk2Path(extractedInclude, _tempDir, null));

            string? extractedLib = Edk2WorkspaceParser.ExtractPathFromLine("  BaseLib|MdePkg/Library/BaseLib/BaseLib.inf # core", 15);
            Assert.AreEqual("MdePkg/Library/BaseLib/BaseLib.inf", extractedLib);

            string extraRoot = Path.Combine(_tempDir, "ExtraPackages");
            Directory.CreateDirectory(Path.Combine(extraRoot, "CustomPkg"));
            string customDec = Path.Combine(extraRoot, "CustomPkg", "CustomPkg.dec");
            File.WriteAllText(customDec, "[Defines]\n");

            Assert.AreEqual(
                Path.GetFullPath(customDec),
                Edk2WorkspaceParser.ResolveEdk2Path("CustomPkg/CustomPkg.dec", _tempDir, extraRoot));
        }
    }
}
