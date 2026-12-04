using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UefiDevExtension.Services;

namespace UefiDevExtension.Tests
{
    [TestClass]
    public class BuildDiagnosticParserTests
    {
        [TestMethod]
        public void ParseLine_ParsesMsvcErrorAndWarning()
        {
            BuildDiagnostic? err = BuildDiagnosticParser.ParseLine(
                @"D:\edk2\MyPkg\MyApp.c(42): error C2065: 'UndefinedSymbol': undeclared identifier");

            Assert.IsNotNull(err);
            Assert.AreEqual(BuildDiagnosticSeverity.Error, err!.Severity);
            Assert.AreEqual(@"D:\edk2\MyPkg\MyApp.c", err.FilePath);
            Assert.AreEqual(42, err.Line);
            Assert.AreEqual("C2065", err.Code);
            Assert.IsTrue(err.Message.Contains("undeclared identifier"));

            BuildDiagnostic? warn = BuildDiagnosticParser.ParseLine(
                @"[STDERR] D:\edk2\MyPkg\MyApp.c(19,7): warning C4100: 'ImageHandle': unreferenced formal parameter");

            Assert.IsNotNull(warn);
            Assert.AreEqual(BuildDiagnosticSeverity.Warning, warn!.Severity);
            Assert.AreEqual(19, warn.Line);
            Assert.AreEqual(7, warn.Column);
            Assert.AreEqual("C4100", warn.Code);
        }

        [TestMethod]
        public void ParseLine_ParsesNasmAndIaslAndEdk2ToolErrors()
        {
            BuildDiagnostic? nasm = BuildDiagnosticParser.ParseLine(
                @"D:\edk2\MdePkg\Library\BaseLib\X64\CpuPause.nasm:31: error: symbol `Missing' not defined");
            Assert.IsNotNull(nasm);
            Assert.AreEqual(BuildDiagnosticSeverity.Error, nasm!.Severity);
            Assert.AreEqual("NASM", nasm.Code);
            Assert.AreEqual(31, nasm.Line);

            Assert.IsTrue(BuildDiagnosticParser.TryMatchIaslLocation(
                @"D:\edk2\OvmfPkg\AcpiTables\Dsdt.asl    114:     Method (TEST, 0)",
                out string iaslFile,
                out int iaslLine));
            Assert.AreEqual(@"D:\edk2\OvmfPkg\AcpiTables\Dsdt.asl", iaslFile);
            Assert.AreEqual(114, iaslLine);

            BuildDiagnostic? iaslDiag = BuildDiagnosticParser.ParseLine(
                @"Error    6126 - syntax error, unexpected PARSEOP_NAME",
                pendingIaslFile: iaslFile,
                pendingIaslLine: iaslLine);
            Assert.IsNotNull(iaslDiag);
            Assert.AreEqual(iaslFile, iaslDiag!.FilePath);
            Assert.AreEqual(114, iaslDiag.Line);
            Assert.AreEqual("IASL6126", iaslDiag.Code);

            BuildDiagnostic? toolErr = BuildDiagnosticParser.ParseLine(
                @"build.py... : error F002: Failed to find module");
            Assert.IsNotNull(toolErr);
            Assert.AreEqual(BuildDiagnosticSeverity.Error, toolErr!.Severity);
            Assert.AreEqual("F002", toolErr.Code);
        }

        [TestMethod]
        public void ParseLine_ResolvesRelativePathAgainstWorkspace()
        {
            string tempWs = Path.Combine(Path.GetTempPath(), "uefi_diag_test_" + Guid.NewGuid().ToString("N"));
            string pkgDir = Path.Combine(tempWs, "MyPkg");
            Directory.CreateDirectory(pkgDir);
            string infFile = Path.Combine(pkgDir, "MyApp.inf");
            File.WriteAllText(infFile, "[Defines]\n");

            try
            {
                BuildDiagnostic? d = BuildDiagnosticParser.ParseLine(
                    @"MyPkg\MyApp.inf(10): error F000: Missing FILE_GUID",
                    workspace: tempWs);

                Assert.IsNotNull(d);
                Assert.AreEqual(infFile, d!.FilePath);
                Assert.AreEqual(10, d.Line);
            }
            finally
            {
                Directory.Delete(tempWs, true);
            }
        }

        [TestMethod]
        public void ParseLine_ReturnsNullForInformationalBuildLines()
        {
            Assert.IsNull(BuildDiagnosticParser.ParseLine("Building ... d:\\edk2\\OvmfPkg\\OvmfPkgX64.dsc [X64]"));
            Assert.IsNull(BuildDiagnosticParser.ParseLine("- Done -"));
        }
    }
}
