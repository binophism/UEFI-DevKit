using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using UefiDevExtension.Options;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Services
{
    public class QemuRunnerService
    {
        private static readonly object QemuLock = new object();
        private static Process? _runningQemu;

        public static event EventHandler<bool>? QemuStateChanged;

        public static bool IsQemuRunning
        {
            get
            {
                lock (QemuLock)
                {
                    return _runningQemu != null && !_runningQemu.HasExited;
                }
            }
        }

        public static bool StopQemu()
        {
            Process? proc;
            lock (QemuLock)
            {
                proc = _runningQemu;
            }

            if (proc == null)
                return false;

            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static Task<bool> LaunchQemuAsync() => LaunchQemuAsync(waitForGdb: false);

        public static async Task<bool> LaunchQemuAsync(bool waitForGdb)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string? solutionDirectory = UefiBuildService.ResolveSolutionDirectory();
            string? activeProjectName = UefiBuildService.ResolveActiveProjectName();
            string? activeInfPath = UefiBuildService.ResolveActiveInfFile();

            UefiArch arch = options.Architecture;
            UefiBuildTarget buildTarget = options.BuildTarget;
            string qemuHint = options.QemuPath;
            string ovmfHint = options.OvmfBiosPath;
            string qemuMemory = options.QemuMemory;
            string virtualFatDir = options.VirtualFatDir;
            string additionalArgs = options.AdditionalQemuArgs;
            QemuBootMode bootMode = options.BootMode;
            bool captureSerial = options.CaptureQemuSerial;
            bool useOvmfVars = options.UseOvmfVars;
            bool showTimestamp = options.ShowTimestamp;

            var discovery = await Task.Run(() =>
            {
                string? qemu = ToolEnvironmentService.FindQemuExecutable(qemuHint, arch);
                string? fw = ToolEnvironmentService.FindOvmfFirmware(workspace, ovmfHint, arch);
                string? vars = (fw != null && useOvmfVars) ? ToolEnvironmentService.FindCompanionVarsFirmware(fw) : null;
                return (qemu, fw, vars);
            });

            if (string.IsNullOrEmpty(discovery.qemu))
            {
                await UefiBuildService.WriteLineAsync(
                    $"Error: Could not locate QEMU executable ({string.Join(" / ", ToolEnvironmentService.GetQemuExecutableNames(arch))}). " +
                    "Please install QEMU or configure the path in Tools -> Options -> UEFI Development.");
                return false;
            }

            if (string.IsNullOrEmpty(discovery.fw))
            {
                await UefiBuildService.WriteLineAsync(
                    "Error: No UEFI/OVMF firmware file found. QEMU's default BIOS (SeaBIOS) cannot run UEFI applications. " +
                    "Build OvmfPkg (or ArmVirtPkg/RiscVVirtPkg) or set the firmware path in Tools -> Options -> UEFI Development.");
                return false;
            }

            var prep = await Task.Run(() => PrepareFatDirectory(
                workspace,
                solutionDirectory,
                activeProjectName,
                activeInfPath,
                arch,
                buildTarget,
                bootMode,
                virtualFatDir,
                discovery.vars));

            if (!string.IsNullOrEmpty(prep.Message))
            {
                await UefiBuildService.WriteLineAsync(prep.Message);
            }

            string args = BuildQemuArguments(
                arch,
                discovery.fw!,
                prep.VarsCopyPath,
                qemuMemory,
                prep.FatDir,
                additionalArgs,
                captureSerial,
                waitForGdb);

            await UefiBuildService.WriteLineAsync("--------------------------------------------------------------------------------");
            await UefiBuildService.WriteLineAsync(waitForGdb ? " Launching QEMU UEFI VM (Paused — GDB stub on tcp::1234)" : " Launching QEMU UEFI Virtual Machine");
            await UefiBuildService.WriteLineAsync($" Executable: {discovery.qemu}");
            await UefiBuildService.WriteLineAsync($" Firmware  : {discovery.fw}");
            if (!string.IsNullOrEmpty(prep.VarsCopyPath))
                await UefiBuildService.WriteLineAsync($" NVRAM Vars: {prep.VarsCopyPath}");
            await UefiBuildService.WriteLineAsync($" Boot Mode : {bootMode}{(prep.IsDriver ? " (Driver load)" : string.Empty)}");
            await UefiBuildService.WriteLineAsync($" App/Driver: {prep.AppEfi ?? "(none - UEFI Shell only)"}");
            await UefiBuildService.WriteLineAsync($" FAT Dir   : {prep.FatDir}");
            await UefiBuildService.WriteLineAsync($" Arguments : {args}");
            if (waitForGdb)
                await UefiBuildService.WriteLineAsync(" Tip       : Connect GDB / LLDB with 'target remote localhost:1234' to resume.");
            await UefiBuildService.WriteLineAsync("--------------------------------------------------------------------------------");

            IVsOutputWindowPane? serialPane = captureSerial ? await UefiBuildService.GetQemuOutputPaneAsync() : null;
            if (serialPane != null)
            {
                serialPane.Clear();
                UefiBuildService.WriteLineThreadSafe(serialPane, "=== QEMU Serial Console Connected ===", showTimestamp);
                serialPane.Activate();
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = discovery.qemu!,
                    Arguments = args,
                    WorkingDirectory = Directory.Exists(workspace) ? workspace : Environment.CurrentDirectory,
                    UseShellExecute = !captureSerial,
                    RedirectStandardOutput = captureSerial,
                    RedirectStandardError = captureSerial,
                    CreateNoWindow = false
                };

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                proc.Exited += (_, __) =>
                {
                    lock (QemuLock)
                    {
                        if (ReferenceEquals(_runningQemu, proc))
                            _runningQemu = null;
                    }
                    QemuStateChanged?.Invoke(null, false);
                    proc.Dispose();
                };

                if (captureSerial && serialPane != null)
                {
                    proc.OutputDataReceived += (_, e) =>
                    {
                        if (e.Data != null)
                            UefiBuildService.WriteLineThreadSafe(serialPane, e.Data, showTimestamp);
                    };
                    proc.ErrorDataReceived += (_, e) =>
                    {
                        if (e.Data != null)
                            UefiBuildService.WriteLineThreadSafe(serialPane, "[QEMU] " + e.Data, showTimestamp);
                    };
                }

                lock (QemuLock)
                {
                    _runningQemu = proc;
                }

                proc.Start();
                if (captureSerial)
                {
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                }

                QemuStateChanged?.Invoke(null, true);
                await UefiBuildService.SetStatusBarAsync(waitForGdb ? "UEFI: QEMU waiting for GDB on :1234" : "UEFI: QEMU started");
                return true;
            }
            catch (Exception ex)
            {
                lock (QemuLock)
                {
                    _runningQemu = null;
                }
                QemuStateChanged?.Invoke(null, false);
                await UefiBuildService.WriteLineAsync($"Error starting QEMU: {ex.Message}");
                return false;
            }
        }

        public static string BuildQemuArguments(
            UefiArch arch,
            string ovmfPath,
            string? ovmfVarsCopyPath,
            string? qemuMemory,
            string? fatDir,
            string? additionalQemuArgs,
            bool captureSerial,
            bool waitForGdb)
        {
            var args = new StringBuilder();
            string extra = additionalQemuArgs?.Trim() ?? string.Empty;

            // Machine defaults for non-x86 architectures when not already specified
            if (!Regex.IsMatch(extra, @"(?:^|\s)(-M|-machine)\b", RegexOptions.IgnoreCase))
            {
                if (arch == UefiArch.AARCH64)
                    args.Append("-M virt -cpu cortex-a57 ");
                else if (arch == UefiArch.ARM)
                    args.Append("-M virt -cpu cortex-a15 ");
                else if (arch == UefiArch.RISCV64)
                    args.Append("-M virt ");
            }

            string ovmfName = Path.GetFileName(ovmfPath);
            if (ovmfName.IndexOf("CODE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Split firmware images (OVMF_CODE.fd) must be mapped as pflash; -bios does not work for them.
                args.Append($"-drive if=pflash,format=raw,readonly=on,file=\"{ovmfPath}\" ");
                if (!string.IsNullOrWhiteSpace(ovmfVarsCopyPath) && File.Exists(ovmfVarsCopyPath))
                {
                    args.Append($"-drive if=pflash,format=raw,file=\"{ovmfVarsCopyPath}\" ");
                }
            }
            else
            {
                args.Append($"-bios \"{ovmfPath}\" ");
            }

            if (!string.IsNullOrWhiteSpace(qemuMemory))
            {
                args.Append($"-m {qemuMemory!.Trim()} ");
            }

            if (!string.IsNullOrWhiteSpace(fatDir) && Directory.Exists(fatDir))
            {
                args.Append($"-drive file=fat:rw:\"{fatDir}\",format=raw ");
            }

            if (captureSerial && !Regex.IsMatch(extra, @"(?:^|\s)-serial\b", RegexOptions.IgnoreCase))
            {
                args.Append("-serial stdio ");
            }

            if (waitForGdb)
            {
                if (!Regex.IsMatch(extra, @"(?:^|\s)(-s|-gdb)\b", RegexOptions.IgnoreCase))
                    args.Append("-s ");
                if (!Regex.IsMatch(extra, @"(?:^|\s)-S\b"))
                    args.Append("-S ");
            }

            if (!string.IsNullOrWhiteSpace(extra))
            {
                args.Append(extra);
            }

            return args.ToString().Trim();
        }

        public static string GenerateStartupScript(string efiName, bool isDriver)
        {
            var script = new StringBuilder();
            script.AppendLine("@echo -off");
            script.AppendLine("for %a in 0 1 2 3 4 5 6 7 8 9");
            script.AppendLine($"  if exist fs%a:\\{efiName} then");
            script.AppendLine("    fs%a:");
            if (isDriver)
            {
                script.AppendLine($"    echo Loading UEFI driver {efiName}...");
                script.AppendLine($"    load {efiName}");
            }
            else
            {
                script.AppendLine($"    {efiName}");
            }
            script.AppendLine("    goto END");
            script.AppendLine("  endif");
            script.AppendLine("endfor");
            script.AppendLine($"echo {efiName} was not found on any file system.");
            script.AppendLine(":END");
            return script.ToString();
        }

        private sealed class FatPreparationResult
        {
            public string FatDir { get; set; } = string.Empty;
            public string? AppEfi { get; set; }
            public string? VarsCopyPath { get; set; }
            public bool IsDriver { get; set; }
            public string Message { get; set; } = string.Empty;
        }

        private static FatPreparationResult PrepareFatDirectory(
            string workspace,
            string? solutionDirectory,
            string? activeProjectName,
            string? activeInfPath,
            UefiArch arch,
            UefiBuildTarget buildTarget,
            QemuBootMode bootMode,
            string configuredFatDir,
            string? sourceVarsPath)
        {
            var result = new FatPreparationResult();

            string fatDir = configuredFatDir;
            if (string.IsNullOrWhiteSpace(fatDir))
            {
                string baseDir = Directory.Exists(workspace) ? workspace : (solutionDirectory ?? Environment.CurrentDirectory);
                fatDir = Path.Combine(baseDir, "run_disk");
            }
            result.FatDir = fatDir;

            try
            {
                Directory.CreateDirectory(fatDir);
            }
            catch (Exception ex)
            {
                result.Message = $"Warning: Could not create virtual FAT directory '{fatDir}': {ex.Message}";
                return result;
            }

            if (!string.IsNullOrWhiteSpace(sourceVarsPath) && File.Exists(sourceVarsPath))
            {
                string varsCopy = Path.Combine(fatDir, Path.GetFileName(sourceVarsPath));
                try
                {
                    if (!File.Exists(varsCopy))
                        File.Copy(sourceVarsPath, varsCopy, false);
                    result.VarsCopyPath = varsCopy;
                }
                catch
                {
                }
            }

            string? shellEfi = FindShellEfi(workspace, arch);
            string bootDir = Path.Combine(fatDir, "EFI", "BOOT");
            string bootFile = Path.Combine(bootDir, GetRemovableMediaBootFileName(arch));

            if (bootMode == QemuBootMode.ShellOnly)
            {
                TryDelete(Path.Combine(fatDir, "startup.nsh"));
                if (shellEfi != null)
                {
                    try
                    {
                        Directory.CreateDirectory(bootDir);
                        File.Copy(shellEfi, bootFile, true);
                    }
                    catch { }
                }
                return result;
            }

            bool isDriver = false;
            if (!string.IsNullOrWhiteSpace(activeInfPath) && File.Exists(activeInfPath))
            {
                isDriver = Edk2WorkspaceParser.ParseInf(activeInfPath!).IsDriver;
            }
            result.IsDriver = isDriver;

            string? sourceEfi = FindApplicationEfi(workspace, solutionDirectory, activeProjectName, activeInfPath, arch, buildTarget);
            if (sourceEfi == null)
            {
                result.Message = activeProjectName != null
                    ? $"Warning: Could not find {activeProjectName}.efi. Build the project first (QEMU will start in the UEFI Shell only)."
                    : "Warning: No active UEFI project selected and no .efi found. QEMU will start in the UEFI Shell only.";
                TryDelete(Path.Combine(fatDir, "startup.nsh"));
                if (shellEfi != null)
                {
                    try
                    {
                        Directory.CreateDirectory(bootDir);
                        File.Copy(shellEfi, bootFile, true);
                    }
                    catch { }
                }
                return result;
            }

            string efiName = Path.GetFileName(sourceEfi);
            try
            {
                File.Copy(sourceEfi, Path.Combine(fatDir, efiName), true);
                result.AppEfi = sourceEfi;

                File.WriteAllText(Path.Combine(fatDir, "startup.nsh"), GenerateStartupScript(efiName, isDriver), Encoding.ASCII);

                Directory.CreateDirectory(bootDir);
                File.Copy(shellEfi ?? sourceEfi, bootFile, true);

                if (shellEfi == null)
                {
                    result.Message = isDriver
                        ? "Note: UEFI Shell (Shell.efi) not found in the EDK II Build folder; a driver cannot be executed cleanly via BOOT*.EFI alone without Shell.efi."
                        : "Note: UEFI Shell (Shell.efi) not found in the EDK II Build folder; the app is booted directly. Its output may disappear quickly unless the app waits for a key press.";
                }
            }
            catch (Exception ex)
            {
                result.Message = $"Warning: Could not prepare '{fatDir}': {ex.Message}";
            }

            return result;
        }

        private static string? FindApplicationEfi(
            string workspace,
            string? solutionDirectory,
            string? activeProjectName,
            string? activeInfPath,
            UefiArch arch,
            UefiBuildTarget buildTarget)
        {
            string configuration = char.ToUpperInvariant(buildTarget.ToString()[0]) +
                                   buildTarget.ToString().Substring(1).ToLowerInvariant();
            string? solutionOutput = solutionDirectory == null
                ? null
                : Path.Combine(solutionDirectory, arch.ToString().ToLowerInvariant(), configuration);

            string? targetModuleName = !string.IsNullOrWhiteSpace(activeInfPath)
                ? Path.GetFileNameWithoutExtension(activeInfPath!)
                : activeProjectName;

            if (!string.IsNullOrWhiteSpace(targetModuleName))
            {
                string efiName = targetModuleName + ".efi";

                if (solutionOutput != null && File.Exists(Path.Combine(solutionOutput, efiName)))
                    return Path.Combine(solutionOutput, efiName);

                string? fromBuild = FindNewest(Path.Combine(workspace, "Build"), efiName);
                if (fromBuild != null)
                    return fromBuild;
            }

            return FindNewest(solutionOutput, "*.efi");
        }

        private static string? FindNewest(string? root, string pattern)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return null;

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

        public static string GetRemovableMediaBootFileName(UefiArch arch)
        {
            switch (arch)
            {
                case UefiArch.IA32: return "BOOTIA32.EFI";
                case UefiArch.ARM: return "BOOTARM.EFI";
                case UefiArch.AARCH64: return "BOOTAA64.EFI";
                case UefiArch.RISCV64: return "BOOTRISCV64.EFI";
                default: return "BOOTX64.EFI";
            }
        }

        private static string? FindShellEfi(string workspace, UefiArch arch)
        {
            string buildDir = Path.Combine(workspace, "Build");
            if (!Directory.Exists(buildDir))
                return null;

            try
            {
                string archDir = Path.DirectorySeparatorChar + arch.ToString() + Path.DirectorySeparatorChar;
                return Directory.GetFiles(buildDir, "Shell.efi", SearchOption.AllDirectories)
                    .Where(f => f.IndexOf(archDir, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }

        public static string? FindQemuExecutable(string userConfiguredPath) =>
            ToolEnvironmentService.FindQemuExecutable(userConfiguredPath, UefiArch.X64);

        public static string? FindOvmfFirmware(string workspace, string userPath) =>
            ToolEnvironmentService.FindOvmfFirmware(workspace, userPath, UefiArch.X64);
    }
}
