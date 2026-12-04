using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UefiDevExtension.Options;

namespace UefiDevExtension.Services
{
    public sealed class ToolProbeResult
    {
        public bool IsAvailable { get; set; }
        public bool IsWarning { get; set; }
        public string Summary { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public string? ResolvedPath { get; set; }
    }

    public sealed class EnvironmentDiagnostics
    {
        public ToolProbeResult Workspace { get; set; } = new ToolProbeResult();
        public ToolProbeResult Toolchain { get; set; } = new ToolProbeResult();
        public ToolProbeResult Nasm { get; set; } = new ToolProbeResult();
        public ToolProbeResult Iasl { get; set; } = new ToolProbeResult();
        public ToolProbeResult Python { get; set; } = new ToolProbeResult();
        public ToolProbeResult Qemu { get; set; } = new ToolProbeResult();
        public ToolProbeResult Firmware { get; set; } = new ToolProbeResult();
    }

    public static class ToolEnvironmentService
    {
        public static EnvironmentDiagnostics InspectEnvironment(
            string workspace,
            string? configuredToolchain,
            string? vsVersion,
            string? qemuHint,
            string? firmwareHint,
            UefiArch arch)
        {
            var diag = new EnvironmentDiagnostics();

            // 1. Workspace
            if (!string.IsNullOrWhiteSpace(workspace) && Directory.Exists(workspace))
            {
                bool hasEdkSetup = File.Exists(Path.Combine(workspace, "edksetup.bat"));
                bool hasMdePkg = Directory.Exists(Path.Combine(workspace, "MdePkg"));
                if (hasEdkSetup && hasMdePkg)
                {
                    diag.Workspace = new ToolProbeResult
                    {
                        IsAvailable = true,
                        Summary = workspace,
                        Detail = $"EDK II workspace verified at {workspace}",
                        ResolvedPath = workspace
                    };
                }
                else
                {
                    diag.Workspace = new ToolProbeResult
                    {
                        IsAvailable = false,
                        IsWarning = true,
                        Summary = $"Incomplete · {workspace}",
                        Detail = hasEdkSetup ? "MdePkg folder is missing." : "edksetup.bat is missing.",
                        ResolvedPath = workspace
                    };
                }
            }
            else
            {
                diag.Workspace = new ToolProbeResult
                {
                    IsAvailable = false,
                    Summary = string.IsNullOrWhiteSpace(workspace) ? "Not configured" : $"Not found · {workspace}",
                    Detail = "Set the EDK II workspace root containing edksetup.bat."
                };
            }

            // 2. Toolchain
            string? toolchain = ResolveToolChainTag(configuredToolchain, vsVersion, workspace);
            if (!string.IsNullOrEmpty(toolchain))
            {
                bool supportedByToolsDef = IsToolchainDefinedInWorkspace(workspace, toolchain!);
                diag.Toolchain = new ToolProbeResult
                {
                    IsAvailable = supportedByToolsDef,
                    IsWarning = !supportedByToolsDef,
                    Summary = supportedByToolsDef ? toolchain! : $"{toolchain} (not in tools_def.txt)",
                    Detail = supportedByToolsDef
                        ? $"Using EDK II toolchain tag {toolchain}"
                        : $"Toolchain {toolchain} was detected, but Conf/tools_def.txt does not appear to define it.",
                    ResolvedPath = toolchain
                };
            }
            else
            {
                diag.Toolchain = new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not detected",
                    Detail = "Install Visual Studio 2022/2026 C++ tools or set Toolchain Tag manually."
                };
            }

            // 3. NASM
            string? nasm = FindNasmExecutable();
            diag.Nasm = nasm != null
                ? new ToolProbeResult { IsAvailable = true, Summary = Path.GetFileName(nasm), Detail = nasm, ResolvedPath = nasm }
                : new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not found",
                    Detail = "Install NASM (winget install NASM.NASM) or place nasm.exe in %LOCALAPPDATA%\\bin\\NASM\\."
                };

            // 4. IASL
            string? iasl = FindIaslExecutable();
            diag.Iasl = iasl != null
                ? new ToolProbeResult { IsAvailable = true, Summary = Path.GetFileName(iasl), Detail = iasl, ResolvedPath = iasl }
                : new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not found",
                    Detail = "Place iasl.exe in %LOCALAPPDATA%\\bin\\IASL\\ or add ACPICA tools to PATH."
                };

            // 5. Python 3
            string? python = FindPythonExecutable();
            diag.Python = python != null
                ? new ToolProbeResult { IsAvailable = true, Summary = Path.GetFileName(python), Detail = python, ResolvedPath = python }
                : new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not found",
                    Detail = "Install Python 3 and ensure python.exe is on PATH or set PYTHON_COMMAND."
                };

            // 6. QEMU
            string? qemu = FindQemuExecutable(qemuHint, arch);
            diag.Qemu = qemu != null
                ? new ToolProbeResult { IsAvailable = true, Summary = Path.GetFileName(qemu), Detail = qemu, ResolvedPath = qemu }
                : new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not found",
                    Detail = $"Install QEMU ({string.Join(" / ", GetQemuExecutableNames(arch))}) or set its path in Settings."
                };

            // 7. Firmware
            string? fw = FindOvmfFirmware(workspace, firmwareHint, arch);
            diag.Firmware = fw != null
                ? new ToolProbeResult { IsAvailable = true, Summary = Path.GetFileName(fw), Detail = fw, ResolvedPath = fw }
                : new ToolProbeResult
                {
                    IsAvailable = false,
                    IsWarning = true,
                    Summary = "Not found",
                    Detail = "Build OvmfPkg / ArmVirtPkg / RiscVVirtPkg or set the firmware image path in Settings."
                };

            return diag;
        }

        public static string? FindBestEdk2Workspace(string? solutionDirectory = null)
        {
            var candidates = new List<string>();

            string? envWorkspace = Environment.GetEnvironmentVariable("WORKSPACE");
            if (!string.IsNullOrWhiteSpace(envWorkspace))
                candidates.Add(envWorkspace!);

            if (!string.IsNullOrWhiteSpace(solutionDirectory))
            {
                var dir = new DirectoryInfo(solutionDirectory);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    candidates.Add(dir.FullName);
                    dir = dir.Parent;
                }
            }

            candidates.AddRange(new[]
            {
                @"D:\edk2",
                @"C:\edk2",
                @"E:\edk2",
                @"D:\src\edk2",
                @"C:\src\edk2",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "edk2"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos", "edk2")
            });

            foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (IsValidEdk2Workspace(candidate))
                    return candidate;
            }

            return null;
        }

        public static bool IsValidEdk2Workspace(string? path)
        {
            return !string.IsNullOrWhiteSpace(path)
                   && Directory.Exists(path)
                   && Directory.Exists(Path.Combine(path, "MdePkg"))
                   && File.Exists(Path.Combine(path, "edksetup.bat"));
        }

        public static string? FindNasmExecutable()
        {
            string? nasmPrefix = Environment.GetEnvironmentVariable("NASM_PREFIX");
            var explicitCandidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(nasmPrefix))
                explicitCandidates.Add(Path.Combine(nasmPrefix!.Trim(), "nasm.exe"));

            explicitCandidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bin", "NASM", "nasm.exe"));
            explicitCandidates.Add(@"C:\Program Files\NASM\nasm.exe");
            explicitCandidates.Add(@"C:\Program Files (x86)\NASM\nasm.exe");
            explicitCandidates.Add(@"C:\NASM\nasm.exe");

            foreach (string candidate in explicitCandidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }

            return FindExecutableOnPath("nasm.exe");
        }

        public static string? FindIaslExecutable()
        {
            string? iaslPrefix = Environment.GetEnvironmentVariable("IASL_PREFIX");
            var explicitCandidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(iaslPrefix))
                explicitCandidates.Add(Path.Combine(iaslPrefix!.Trim(), "iasl.exe"));

            explicitCandidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bin", "IASL", "iasl.exe"));
            explicitCandidates.Add(@"C:\ASL\iasl.exe");
            explicitCandidates.Add(@"C:\acpica\iasl.exe");
            explicitCandidates.Add(@"C:\Program Files\ACPICA\iasl.exe");

            foreach (string candidate in explicitCandidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }

            return FindExecutableOnPath("iasl.exe");
        }

        public static string? FindPythonExecutable()
        {
            string? pythonCmd = Environment.GetEnvironmentVariable("PYTHON_COMMAND");
            if (!string.IsNullOrWhiteSpace(pythonCmd) && File.Exists(pythonCmd))
                return pythonCmd;

            string? onPath = FindExecutableOnPath("python.exe");
            if (onPath != null && !IsWindowsStoreStub(onPath))
                return onPath;

            string? pyLauncher = FindExecutableOnPath("py.exe");
            if (pyLauncher != null)
                return pyLauncher;

            string[] roots =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python"),
                @"C:\Program Files",
                @"C:\Python313",
                @"C:\Python312",
                @"C:\Python311",
                @"C:\Python310"
            };

            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                    continue;

                string direct = Path.Combine(root, "python.exe");
                if (File.Exists(direct))
                    return direct;

                try
                {
                    string? match = Directory.GetDirectories(root, "Python3*")
                        .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                        .Select(d => Path.Combine(d, "python.exe"))
                        .FirstOrDefault(File.Exists);
                    if (match != null)
                        return match;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }

            return onPath;
        }

        private static bool IsWindowsStoreStub(string exePath)
        {
            return exePath.IndexOf(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static void ConfigureExternalToolEnvironment(ProcessStartInfo startInfo)
        {
            var prependedPathEntries = new List<string>();

            // When launched from Visual Studio (devenv.exe), VS*COMNTOOLS may be defined without
            // VCToolsInstallDir, which causes EDK II's set_vsprefix_envs.bat to skip vcvars32.bat.
            if (string.IsNullOrWhiteSpace(startInfo.EnvironmentVariables["VCToolsInstallDir"]))
            {
                startInfo.EnvironmentVariables.Remove("VS180COMNTOOLS");
                startInfo.EnvironmentVariables.Remove("VS170COMNTOOLS");
                startInfo.EnvironmentVariables.Remove("VS160COMNTOOLS");
                startInfo.EnvironmentVariables.Remove("VSINSTALLDIR");
                startInfo.EnvironmentVariables.Remove("VCToolsVersion");
            }

            string? nasmExe = FindNasmExecutable();
            if (nasmExe != null)
            {
                string? nasmDir = Path.GetDirectoryName(nasmExe);
                if (!string.IsNullOrEmpty(nasmDir))
                {
                    startInfo.EnvironmentVariables["NASM_PREFIX"] = nasmDir!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    prependedPathEntries.Add(nasmDir);
                }
            }

            string? iaslExe = FindIaslExecutable();
            if (iaslExe != null)
            {
                string? iaslDir = Path.GetDirectoryName(iaslExe);
                if (!string.IsNullOrEmpty(iaslDir))
                {
                    startInfo.EnvironmentVariables["IASL_PREFIX"] = iaslDir!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    prependedPathEntries.Add(iaslDir);
                }
            }

            // EDK II toolsetup.bat and build.bat invoke %PYTHON_COMMAND% unquoted, so never assign
            // an unquoted path containing spaces (e.g. "C:\Program Files\Python314\python.exe").
            string? existingPythonCmd = startInfo.EnvironmentVariables["PYTHON_COMMAND"];
            if (!string.IsNullOrWhiteSpace(existingPythonCmd) &&
                existingPythonCmd!.IndexOf(' ') >= 0 &&
                !existingPythonCmd.TrimStart().StartsWith("\"", StringComparison.Ordinal) &&
                File.Exists(existingPythonCmd))
            {
                string? existingDir = Path.GetDirectoryName(existingPythonCmd);
                if (!string.IsNullOrEmpty(existingDir))
                    prependedPathEntries.Add(existingDir!);
                startInfo.EnvironmentVariables["PYTHON_COMMAND"] = "python";
            }
            else if (string.IsNullOrWhiteSpace(existingPythonCmd))
            {
                string? pythonExe = FindPythonExecutable();
                if (pythonExe != null && !IsWindowsStoreStub(pythonExe))
                {
                    string fileName = Path.GetFileName(pythonExe);
                    if (string.Equals(fileName, "py.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        startInfo.EnvironmentVariables["PYTHON_COMMAND"] = "py -3";
                    }
                    else
                    {
                        string? pythonDir = Path.GetDirectoryName(pythonExe);
                        if (!string.IsNullOrEmpty(pythonDir))
                            prependedPathEntries.Add(pythonDir!);
                        startInfo.EnvironmentVariables["PYTHON_COMMAND"] = "python";
                    }
                }
            }

            if (prependedPathEntries.Count > 0)
            {
                string existingPath = startInfo.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                startInfo.EnvironmentVariables["PATH"] = string.Join(";", prependedPathEntries.Distinct(StringComparer.OrdinalIgnoreCase)) + ";" + existingPath;
            }
        }

        public static string? ResolveToolChainTag(string? configuredTag, string? vsVersion, string? workspace)
        {
            if (!string.IsNullOrWhiteSpace(configuredTag))
                return configuredTag!.Trim();

            string? detected = MapVsMajorVersionToTag(vsVersion);

            if (detected == null)
            {
                string vsWherePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "Microsoft Visual Studio",
                    "Installer",
                    "vswhere.exe");
                if (File.Exists(vsWherePath))
                {
                    try
                    {
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = vsWherePath,
                            Arguments = "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationVersion",
                            UseShellExecute = false,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            CreateNoWindow = true
                        };

                        using var process = Process.Start(startInfo);
                        if (process != null)
                        {
                            string version = process.StandardOutput.ReadToEnd().Trim();
                            process.WaitForExit();
                            detected = MapVsMajorVersionToTag(version);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            // If tools_def.txt exists and doesn't define VS2026 yet (older EDK II checkouts), fall back cleanly to VS2022/VS2019.
            if (detected != null && !string.IsNullOrWhiteSpace(workspace))
            {
                if (!IsToolchainDefinedInWorkspace(workspace!, detected))
                {
                    foreach (string fallback in new[] { "VS2022", "VS2019" })
                    {
                        if (IsToolchainDefinedInWorkspace(workspace!, fallback))
                            return fallback;
                    }
                }
            }

            return detected;
        }

        public static string? MapVsMajorVersionToTag(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return null;
            string v = version!.Trim();
            if (v.StartsWith("18.", StringComparison.OrdinalIgnoreCase))
                return "VS2026";
            if (v.StartsWith("17.", StringComparison.OrdinalIgnoreCase))
                return "VS2022";
            if (v.StartsWith("16.", StringComparison.OrdinalIgnoreCase))
                return "VS2019";
            return null;
        }

        public static bool IsToolchainDefinedInWorkspace(string? workspace, string tag)
        {
            if (string.IsNullOrWhiteSpace(workspace) || string.IsNullOrWhiteSpace(tag))
                return true;

            string toolsDef = Path.Combine(workspace, "Conf", "tools_def.txt");
            if (!File.Exists(toolsDef))
                return true; // Before edksetup runs, Conf/tools_def.txt may not exist yet

            try
            {
                foreach (string line in File.ReadLines(toolsDef))
                {
                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    if (line.IndexOf("_" + tag + "_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.StartsWith("DEFINE " + tag, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }
            catch
            {
                return true;
            }
        }

        public static string[] GetQemuExecutableNames(UefiArch arch)
        {
            switch (arch)
            {
                case UefiArch.IA32:
                    return new[] { "qemu-system-i386.exe", "qemu-system-x86_64.exe" };
                case UefiArch.ARM:
                    return new[] { "qemu-system-arm.exe" };
                case UefiArch.AARCH64:
                    return new[] { "qemu-system-aarch64.exe" };
                case UefiArch.RISCV64:
                    return new[] { "qemu-system-riscv64.exe" };
                default:
                    return new[] { "qemu-system-x86_64.exe" };
            }
        }

        public static string? FindQemuExecutable(string? userConfiguredPath, UefiArch arch = UefiArch.X64)
        {
            string[] preferredNames = GetQemuExecutableNames(arch);

            if (!string.IsNullOrWhiteSpace(userConfiguredPath))
            {
                string trimmed = userConfiguredPath!.Trim();
                bool isDefaultX64Placeholder = string.Equals(trimmed, "qemu-system-x86_64", StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(trimmed, "qemu-system-x86_64.exe", StringComparison.OrdinalIgnoreCase);

                // If the user didn't customize a specific binary and picked a non-X64 arch, try the arch-specific binary first.
                if (!isDefaultX64Placeholder || arch == UefiArch.X64)
                {
                    if (File.Exists(trimmed))
                        return trimmed;

                    string? onPath = FindExecutableOnPath(trimmed);
                    if (onPath != null)
                        return onPath;
                }
            }

            foreach (string exeName in preferredNames)
            {
                string? onPath = FindExecutableOnPath(exeName);
                if (onPath != null)
                    return onPath;

                string[] standardFolders =
                {
                    @"C:\Program Files\qemu",
                    @"C:\Program Files (x86)\qemu",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\qemu")
                };

                foreach (string folder in standardFolders)
                {
                    string candidate = Path.Combine(folder, exeName);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            return null;
        }

        public static string? FindOvmfFirmware(string? workspace, string? userPath, UefiArch arch = UefiArch.X64)
        {
            if (!string.IsNullOrWhiteSpace(userPath))
            {
                string trimmed = userPath!.Trim();
                if (File.Exists(trimmed))
                    return trimmed;

                if (!string.IsNullOrWhiteSpace(workspace))
                {
                    string full = Path.Combine(workspace, trimmed);
                    if (File.Exists(full))
                        return full;
                }
            }

            if (string.IsNullOrWhiteSpace(workspace) || !Directory.Exists(workspace))
                return null;

            string[] firmwareNames = GetPreferredFirmwareNames(arch);
            string buildDir = Path.Combine(workspace, "Build");
            if (Directory.Exists(buildDir))
            {
                foreach (string name in firmwareNames)
                {
                    string? found = FindNewestFile(buildDir, name);
                    if (found != null)
                        return found;
                }
            }

            try
            {
                foreach (string pattern in new[] { "OVMF*.fd", "QEMU_EFI*.fd", "RISCV_VIRT*.fd" })
                {
                    string? prebuilt = Directory.GetFiles(workspace, pattern, SearchOption.AllDirectories)
                        .Where(f => Path.GetFileName(f).IndexOf("VARS", StringComparison.OrdinalIgnoreCase) < 0)
                        .OrderByDescending(File.GetLastWriteTimeUtc)
                        .FirstOrDefault();
                    if (prebuilt != null)
                        return prebuilt;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }

            return null;
        }

        public static string[] GetPreferredFirmwareNames(UefiArch arch)
        {
            switch (arch)
            {
                case UefiArch.ARM:
                case UefiArch.AARCH64:
                    return new[] { "QEMU_EFI.fd", "OVMF.fd", "OVMF_CODE.fd" };
                case UefiArch.RISCV64:
                    return new[] { "RISCV_VIRT_CODE.fd", "RISCV_VIRT.fd", "OVMF.fd" };
                default:
                    return new[] { "OVMF.fd", "OVMF_CODE.fd" };
            }
        }

        public static string? FindCompanionVarsFirmware(string codeFirmwarePath)
        {
            if (string.IsNullOrWhiteSpace(codeFirmwarePath) || !File.Exists(codeFirmwarePath))
                return null;

            string? dir = Path.GetDirectoryName(codeFirmwarePath);
            if (string.IsNullOrEmpty(dir))
                return null;

            string fileName = Path.GetFileName(codeFirmwarePath);
            if (fileName.IndexOf("CODE", StringComparison.OrdinalIgnoreCase) < 0)
                return null;

            string candidate = Path.Combine(dir!, fileName.Replace("CODE", "VARS").Replace("code", "vars"));
            if (File.Exists(candidate))
                return candidate;

            string defaultVars = Path.Combine(dir!, "OVMF_VARS.fd");
            return File.Exists(defaultVars) ? defaultVars : null;
        }

        public static string? FindExecutableOnPath(string fileOrCommand)
        {
            if (string.IsNullOrWhiteSpace(fileOrCommand))
                return null;

            string name = fileOrCommand.Trim();
            string[] pathEntries = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator);

            foreach (string entry in pathEntries)
            {
                string dir = entry.Trim();
                if (dir.Length == 0)
                    continue;

                try
                {
                    string combined = Path.Combine(dir, name);
                    if (File.Exists(combined))
                        return combined;
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(combined + ".exe"))
                        return combined + ".exe";
                }
                catch
                {
                }
            }

            return null;
        }

        private static string? FindNewestFile(string root, string pattern)
        {
            try
            {
                return Directory.GetFiles(root, pattern, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
