using System;
using System.IO;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UefiDevExtension.Options;
using UefiDevExtension.Services;

namespace UefiDevExtension.Tests
{
    [TestClass]
    public class IntelliSenseAndQemuTests
    {
        [TestMethod]
        public void IntelliSense_UpdatesVcxprojIdempotentlyForTargetArchitecture()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "uefi_isense_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string vcxproj = Path.Combine(tempDir, "App.vcxproj");

            File.WriteAllText(vcxproj,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
                "  <PropertyGroup>\n" +
                "    <NMakeIncludeSearchPath>$(NMakeIncludeSearchPath)</NMakeIncludeSearchPath>\n" +
                "  </PropertyGroup>\n" +
                "</Project>\n");

            try
            {
                bool first = IntelliSenseService.ConfigureProjectFile(vcxproj, @"D:\edk2", null, UefiArch.AARCH64);
                Assert.IsTrue(first);

                XDocument doc = XDocument.Load(vcxproj);
                XNamespace ns = doc.Root!.Name.Namespace;
                string inc = doc.Root.Element(ns + "PropertyGroup")!.Element(ns + "NMakeIncludeSearchPath")!.Value;
                string defs = doc.Root.Element(ns + "PropertyGroup")!.Element(ns + "NMakePreprocessorDefinitions")!.Value;

                Assert.IsTrue(inc.Contains(@"D:\edk2\MdePkg\Include\AArch64"));
                Assert.IsTrue(defs.Contains("MDE_CPU_AARCH64"));

                // Second pass must be a no-op
                bool second = IntelliSenseService.ConfigureProjectFile(vcxproj, @"D:\edk2", null, UefiArch.AARCH64);
                Assert.IsFalse(second);
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public void QemuRunner_BuildsExpectedArgumentsAndStartupScript()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "uefi_qemu_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string ovmfCode = Path.Combine(tempDir, "OVMF_CODE.fd");
            string ovmfVars = Path.Combine(tempDir, "OVMF_VARS.fd");
            string fatDir = Path.Combine(tempDir, "run_disk");
            Directory.CreateDirectory(fatDir);
            File.WriteAllText(ovmfCode, "code");
            File.WriteAllText(ovmfVars, "vars");

            try
            {
                string x64Args = QemuRunnerService.BuildQemuArguments(
                    UefiArch.X64,
                    ovmfCode,
                    ovmfVars,
                    "512M",
                    fatDir,
                    "-net none",
                    captureSerial: true,
                    waitForGdb: true);

                Assert.IsTrue(x64Args.Contains($"-drive if=pflash,format=raw,readonly=on,file=\"{ovmfCode}\""));
                Assert.IsTrue(x64Args.Contains($"-drive if=pflash,format=raw,file=\"{ovmfVars}\""));
                Assert.IsTrue(x64Args.Contains("-serial stdio"));
                Assert.IsTrue(x64Args.Contains("-s -S"));

                string armArgs = QemuRunnerService.BuildQemuArguments(
                    UefiArch.AARCH64,
                    Path.Combine(tempDir, "QEMU_EFI.fd"),
                    null,
                    "1G",
                    fatDir,
                    "",
                    captureSerial: false,
                    waitForGdb: false);

                Assert.IsTrue(armArgs.StartsWith("-M virt -cpu cortex-a57", StringComparison.Ordinal));

                string appScript = QemuRunnerService.GenerateStartupScript("MyApp.efi", isDriver: false);
                Assert.IsTrue(appScript.Contains("MyApp.efi"));
                Assert.IsFalse(appScript.Contains("load MyApp.efi"));

                string drvScript = QemuRunnerService.GenerateStartupScript("MyDriver.efi", isDriver: true);
                Assert.IsTrue(drvScript.Contains("load MyDriver.efi"));
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public void ToolEnvironment_MapsArchitecturesAndVsVersions()
        {
            Assert.AreEqual("VS2026", ToolEnvironmentService.MapVsMajorVersionToTag("18.12.12412"));
            Assert.AreEqual("VS2022", ToolEnvironmentService.MapVsMajorVersionToTag("17.14.0"));
            Assert.AreEqual("qemu-system-aarch64.exe", ToolEnvironmentService.GetQemuExecutableNames(UefiArch.AARCH64)[0]);
            Assert.AreEqual("BOOTAA64.EFI", QemuRunnerService.GetRemovableMediaBootFileName(UefiArch.AARCH64));
        }

        [TestMethod]
        public void ToolEnvironment_ValidatesWorkspaceAndToolsDef()
        {
            string tempWs = Path.Combine(Path.GetTempPath(), "uefi_env_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tempWs, "MdePkg"));
            Directory.CreateDirectory(Path.Combine(tempWs, "Conf"));
            File.WriteAllText(Path.Combine(tempWs, "edksetup.bat"), "@echo off\n");
            File.WriteAllText(Path.Combine(tempWs, "Conf", "tools_def.txt"), "*_VS2022_*_*_FAMILY = MSFT\n");

            try
            {
                Assert.IsTrue(ToolEnvironmentService.IsValidEdk2Workspace(tempWs));
                Assert.IsTrue(ToolEnvironmentService.IsToolchainDefinedInWorkspace(tempWs, "VS2022"));
                Assert.IsFalse(ToolEnvironmentService.IsToolchainDefinedInWorkspace(tempWs, "VS2099"));

                // When VS2026 isn't in tools_def.txt, ResolveToolChainTag falls back to VS2022
                Assert.AreEqual("VS2022", ToolEnvironmentService.ResolveToolChainTag(null, "18.12.0", tempWs));
            }
            finally
            {
                Directory.Delete(tempWs, true);
            }
        }

        [TestMethod]
        public void ConfigureExternalToolEnvironment_NormalizesPythonAndClearsStaleVsVars()
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                UseShellExecute = false
            };
            psi.EnvironmentVariables["VS180COMNTOOLS"] = @"C:\Dummy\Tools\";
            psi.EnvironmentVariables.Remove("VCToolsInstallDir");

            string fakePythonDir = Path.Combine(Path.GetTempPath(), "Py With Space " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fakePythonDir);
            string fakePython = Path.Combine(fakePythonDir, "python.exe");
            File.WriteAllText(fakePython, "");
            psi.EnvironmentVariables["PYTHON_COMMAND"] = fakePython;

            try
            {
                ToolEnvironmentService.ConfigureExternalToolEnvironment(psi);

                Assert.IsFalse(psi.EnvironmentVariables.ContainsKey("VS180COMNTOOLS"));
                Assert.AreEqual("python", psi.EnvironmentVariables["PYTHON_COMMAND"]);
                Assert.IsTrue((psi.EnvironmentVariables["PATH"] ?? "").Contains(fakePythonDir));
            }
            finally
            {
                Directory.Delete(fakePythonDir, true);
            }
        }

        [TestMethod]
        public void BuildPackagesPath_SkipsRelativeWorkspaceDscAndIncludesExternalDsc()
        {
            Assert.AreEqual(string.Empty, UefiBuildService.BuildPackagesPath(@"D:\edk2", "OvmfPkg/OvmfPkgX64.dsc", null, null));
            Assert.AreEqual(
                @"C:\Repos\MyApp",
                UefiBuildService.BuildPackagesPath(@"D:\edk2", @"C:\Repos\MyApp\MyApp.dsc", null, null));
            Assert.AreEqual(
                @"C:\Repos\MyApp;D:\edk2-platforms",
                UefiBuildService.BuildPackagesPath(@"D:\edk2", @"C:\Repos\MyApp\MyApp.dsc", null, @"D:\edk2-platforms"));
        }

        [TestMethod]
        public void BuildRunnerScript_GeneratesCleanBuildAndRebuildCommands()
        {
            string rebuildScript = UefiBuildService.BuildRunnerScript(
                @"D:\edk2",
                @"C:\Repos\MyApp\MyApp.dsc",
                "MyApp.inf",
                UefiArch.X64,
                UefiBuildTarget.DEBUG,
                4,
                isClean: true,
                isRebuild: true,
                "VS2026",
                @"C:\Temp\edk.log");

            Assert.IsTrue(rebuildScript.Contains("call edksetup.bat VS2026"));
            Assert.IsTrue(rebuildScript.Contains("if not defined PYTHONPATH"));
            Assert.IsTrue(rebuildScript.Contains("call build clean -p \"C:\\Repos\\MyApp\\MyApp.dsc\" -m \"MyApp.inf\" -a X64 -t VS2026 -b DEBUG"));
            Assert.IsTrue(rebuildScript.Contains("call build -p \"C:\\Repos\\MyApp\\MyApp.dsc\" -m \"MyApp.inf\" -a X64 -t VS2026 -b DEBUG -n 4"));

            string cleanOnlyScript = UefiBuildService.BuildRunnerScript(
                @"D:\edk2",
                "OvmfPkg/OvmfPkgX64.dsc",
                null,
                UefiArch.X64,
                UefiBuildTarget.RELEASE,
                8,
                isClean: true,
                isRebuild: false,
                "VS2026",
                null);

            Assert.IsTrue(cleanOnlyScript.Contains("call build clean -p \"OvmfPkg/OvmfPkgX64.dsc\" -a X64 -t VS2026 -b RELEASE"));
            Assert.IsFalse(cleanOnlyScript.Contains(" -n 8"));
        }
    }
}
