using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using UefiDevExtension.Options;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Services
{
    public sealed class BuildStatusEventArgs : EventArgs
    {
        public bool IsBuilding { get; set; }
        public bool? Succeeded { get; set; }
        public string Summary { get; set; } = string.Empty;
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
    }

    public class UefiBuildService
    {
        private static readonly Guid UefiOutputPaneGuid = new Guid("B9743588-4A59-4D8B-9B2E-314FA4E289C3");
        private static readonly Guid QemuOutputPaneGuid = new Guid("5E43062C-6F38-4D90-A71C-B3E179B842F1");

        private static readonly object BuildLock = new object();
        private static IVsOutputWindowPane? _outputPane;
        private static IVsOutputWindowPane? _qemuOutputPane;
        private static ErrorListProvider? _errorListProvider;
        private static Process? _currentProcess;
        private static bool _isBuilding;
        private static bool _cancelRequested;

        public static event EventHandler<BuildStatusEventArgs>? BuildStateChanged;

        public static bool IsBuilding
        {
            get
            {
                lock (BuildLock)
                {
                    return _isBuilding;
                }
            }
        }

        public static Task<IVsOutputWindowPane?> GetOutputPaneAsync() =>
            GetOrCreateOutputPaneAsync(UefiOutputPaneGuid, "UEFI Development", isQemu: false);

        public static Task<IVsOutputWindowPane?> GetQemuOutputPaneAsync() =>
            GetOrCreateOutputPaneAsync(QemuOutputPaneGuid, "UEFI QEMU Serial", isQemu: true);

        private static async Task<IVsOutputWindowPane?> GetOrCreateOutputPaneAsync(Guid paneGuid, string title, bool isQemu)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            IVsOutputWindowPane? cached = isQemu ? _qemuOutputPane : _outputPane;
            if (cached != null)
                return cached;

            var outputWindow = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsOutputWindow)) as IVsOutputWindow;
            if (outputWindow == null)
                return null;

            Guid g = paneGuid;
            int hr = outputWindow.GetPane(ref g, out IVsOutputWindowPane? pane);
            if (hr != VSConstants.S_OK || pane == null)
            {
                outputWindow.CreatePane(ref g, title, 1, 1);
                outputWindow.GetPane(ref g, out pane);
            }

            if (isQemu)
                _qemuOutputPane = pane;
            else
                _outputPane = pane;

            return pane;
        }

        public static async Task WriteLineAsync(string message)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var pane = await GetOutputPaneAsync();
            if (pane != null)
            {
                var options = UefiOptionsPage.Instance;
                WriteLineThreadSafe(pane, message, options.ShowTimestamp);
            }
        }

        public static void WriteLineThreadSafe(IVsOutputWindowPane? pane, string message, bool showTimestamp)
        {
            if (pane == null)
                return;

            string prefix = showTimestamp ? $"[{DateTime.Now:HH:mm:ss}] " : string.Empty;
#pragma warning disable VSTHRD010 // OutputStringThreadSafe is explicitly thread-safe per VS SDK contract.
            pane.OutputStringThreadSafe(prefix + message + Environment.NewLine);
#pragma warning restore VSTHRD010
        }

        public static async Task SetStatusBarAsync(string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var statusBar = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsStatusbar)) as IVsStatusbar;
            statusBar?.SetText(text);
        }

        public static bool CancelBuild()
        {
            Process? procToKill;
            lock (BuildLock)
            {
                if (!_isBuilding || _currentProcess == null)
                    return false;

                _cancelRequested = true;
                procToKill = _currentProcess;
            }

            try
            {
                if (!procToKill.HasExited)
                {
                    KillProcessTree(procToKill.Id);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static Task<bool> RunBuildAsync(bool isClean, bool isRebuild = false) =>
            RunBuildInternalAsync(isClean, isRebuild, moduleInfPath: null);

        public static Task<bool> RunModuleBuildAsync(string infPath, bool isClean = false, bool isRebuild = false) =>
            RunBuildInternalAsync(isClean, isRebuild, moduleInfPath: infPath);

        private static async Task<bool> RunBuildInternalAsync(bool isClean, bool isRebuild, string? moduleInfPath)
        {
            lock (BuildLock)
            {
                if (_isBuilding)
                {
                    UefiPackage.RunFireAndForget(async () =>
                    {
                        await WriteLineAsync("Warning: A UEFI build process is already in progress!");
                    }, "UefiDevKit/BuildAlreadyRunning");
                    return false;
                }

                _isBuilding = true;
                _cancelRequested = false;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            RaiseBuildStateChanged(isBuilding: true, succeeded: null, summary: "Building…", errors: 0, warnings: 0);

            try
            {
                var options = UefiOptionsPage.Instance;
                var pane = await GetOutputPaneAsync();
                if (pane != null)
                {
                    pane.Activate();
                    if (options.ClearOutputOnBuild)
                    {
                        pane.Clear();
                    }
                }

                ClearErrorList();

                string workspace = ResolveWorkspace(options);
                if (!Directory.Exists(workspace))
                {
                    WriteLineThreadSafe(pane, $"Error: Workspace path '{workspace}' does not exist. Please check Tools -> Options -> UEFI Development.", options.ShowTimestamp);
                    await SetStatusBarAsync("UEFI: Build failed (invalid workspace)");
                    RaiseBuildStateChanged(false, false, "Invalid workspace", 1, 0);
                    return false;
                }

                var dte = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SDTE)) as EnvDTE.DTE;
                string? vsVersion = dte?.Version;
                string? toolChainTag = ToolEnvironmentService.ResolveToolChainTag(options.ToolChainTag, vsVersion, workspace);
                if (toolChainTag == null)
                {
                    WriteLineThreadSafe(pane, "Error: Could not detect a supported Visual Studio installation. Install Visual Studio 2022 or 2026, or set a tool chain tag manually in Tools -> Options -> UEFI Development.", options.ShowTimestamp);
                    await SetStatusBarAsync("UEFI: Build failed (Visual Studio toolchain not found)");
                    RaiseBuildStateChanged(false, false, "Toolchain not found", 1, 0);
                    return false;
                }

                string activeDsc = ResolveActiveProjectDsc() ?? options.ActiveDsc;
                string? normalizedModuleArg = NormalizeModuleArgument(moduleInfPath, workspace, options.PackagesPath);
                string actionName = isRebuild ? "Rebuild" : (isClean ? "Clean" : "Build");
                if (normalizedModuleArg != null)
                    actionName += $" Module ({Path.GetFileName(normalizedModuleArg)})";

                bool showTimestamp = options.ShowTimestamp;
                WriteLineThreadSafe(pane, "================================================================================", showTimestamp);
                WriteLineThreadSafe(pane, $" Starting UEFI {actionName}", showTimestamp);
                WriteLineThreadSafe(pane, $" Workspace : {workspace}", showTimestamp);
                WriteLineThreadSafe(pane, $" Platform  : {activeDsc}", showTimestamp);
                if (normalizedModuleArg != null)
                    WriteLineThreadSafe(pane, $" Module    : {normalizedModuleArg}", showTimestamp);
                WriteLineThreadSafe(pane, $" Arch      : {options.Architecture}", showTimestamp);
                WriteLineThreadSafe(pane, $" Toolchain : {toolChainTag}", showTimestamp);
                WriteLineThreadSafe(pane, $" Target    : {options.BuildTarget}", showTimestamp);
                WriteLineThreadSafe(pane, "================================================================================", showTimestamp);
                await SetStatusBarAsync($"UEFI: {actionName} in progress...");

                string? solutionDirectory = ResolveSolutionDirectory();
                string? activeProjectName = ResolveActiveProjectName();
                string packagesPathOption = options.PackagesPath;
                UefiArch arch = options.Architecture;
                UefiBuildTarget buildTarget = options.BuildTarget;
                int threadCount = Math.Max(1, options.ThreadCount);
                bool populateErrorList = options.PopulateErrorList;

                var diagnostics = new List<BuildDiagnostic>();
                var stopwatch = Stopwatch.StartNew();

                bool success = await Task.Run(() => ExecuteProcess(
                    workspace,
                    packagesPathOption,
                    activeDsc,
                    normalizedModuleArg,
                    arch,
                    buildTarget,
                    threadCount,
                    isClean,
                    isRebuild,
                    toolChainTag,
                    pane,
                    showTimestamp,
                    populateErrorList ? diagnostics : null));

                stopwatch.Stop();
                string duration = $"{stopwatch.Elapsed.TotalSeconds:F2}s";

                bool wasCancelled;
                lock (BuildLock)
                {
                    wasCancelled = _cancelRequested;
                }

                int errorCount = 0;
                int warningCount = 0;
                if (populateErrorList && diagnostics.Count > 0)
                {
                    await PopulateErrorListAsync(diagnostics);
                    errorCount = diagnostics.Count(d => d.Severity == BuildDiagnosticSeverity.Error);
                    warningCount = diagnostics.Count(d => d.Severity == BuildDiagnosticSeverity.Warning);
                }

                if (wasCancelled)
                {
                    WriteLineThreadSafe(pane, $"\n>>> UEFI {actionName} CANCELLED after {duration} <<<", showTimestamp);
                    await SetStatusBarAsync($"UEFI: {actionName} cancelled ({duration})");
                    RaiseBuildStateChanged(false, false, $"Cancelled ({duration})", errorCount, warningCount);
                    return false;
                }

                if (success)
                {
                    if (!isClean && solutionDirectory != null)
                    {
                        string[] copyMessages = await Task.Run(() =>
                            CopyBuildOutputs(workspace, activeDsc, arch, buildTarget, toolChainTag, solutionDirectory, activeProjectName, moduleInfPath));
                        foreach (string copyMessage in copyMessages)
                        {
                            WriteLineThreadSafe(pane, copyMessage, showTimestamp);
                        }
                    }

                    string summary = warningCount > 0 ? $"{duration}, {warningCount} warning(s)" : duration;
                    WriteLineThreadSafe(pane, $"\n>>> UEFI {actionName} SUCCEEDED in {summary} <<<", showTimestamp);
                    await SetStatusBarAsync($"UEFI: {actionName} succeeded ({summary})");
                    RaiseBuildStateChanged(false, true, $"Succeeded ({summary})", errorCount, warningCount);
                }
                else
                {
                    string summary = $"{duration}, {errorCount} error(s), {warningCount} warning(s)";
                    WriteLineThreadSafe(pane, $"\n>>> UEFI {actionName} FAILED after {summary} <<<", showTimestamp);
                    await SetStatusBarAsync($"UEFI: {actionName} failed ({summary})");
                    RaiseBuildStateChanged(false, false, $"Failed ({summary})", errorCount, warningCount);
                }

                return success;
            }
            finally
            {
                lock (BuildLock)
                {
                    _isBuilding = false;
                    _currentProcess = null;
                }
            }
        }

        private static bool ExecuteProcess(
            string workspace,
            string packagesPathOption,
            string activeDsc,
            string? moduleInfArg,
            UefiArch arch,
            UefiBuildTarget buildTarget,
            int threadCount,
            bool isClean,
            bool isRebuild,
            string toolChainTag,
            IVsOutputWindowPane? pane,
            bool showTimestamp,
            List<BuildDiagnostic>? diagnostics)
        {
            string edkSetupBat = Path.Combine(workspace, "edksetup.bat");
            bool hasEdkSetup = File.Exists(edkSetupBat);

            string? edkSetupLog = hasEdkSetup
                ? Path.Combine(Path.GetTempPath(), $"uefi_edksetup_{Guid.NewGuid():N}.log")
                : null;
            string runnerCmd = Path.Combine(Path.GetTempPath(), $"uefi_build_{Guid.NewGuid():N}.cmd");

            string scriptContents = BuildRunnerScript(
                workspace,
                activeDsc,
                moduleInfArg,
                arch,
                buildTarget,
                threadCount,
                isClean,
                isRebuild,
                toolChainTag,
                hasEdkSetup ? edkSetupLog : null);

            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{runnerCmd}\"\"",
                WorkingDirectory = workspace,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            startInfo.EnvironmentVariables["WORKSPACE"] = workspace;

            string packagesPath = BuildPackagesPath(workspace, activeDsc, moduleInfArg, packagesPathOption);
            if (!string.IsNullOrWhiteSpace(packagesPath))
            {
                startInfo.EnvironmentVariables["PACKAGES_PATH"] = packagesPath;
            }

            ToolEnvironmentService.ConfigureExternalToolEnvironment(startInfo);

            string? pendingIaslFile = null;
            int pendingIaslLine = 0;
            object diagLock = new object();

            void HandleLine(string? line, bool isErrorStream)
            {
                if (line == null)
                    return;

                string outputText = isErrorStream ? "[STDERR] " + line : line;
                WriteLineThreadSafe(pane, outputText, showTimestamp);

                if (diagnostics == null)
                    return;

                lock (diagLock)
                {
                    if (BuildDiagnosticParser.TryMatchIaslLocation(line, out string iaslFile, out int iaslLine))
                    {
                        pendingIaslFile = iaslFile;
                        pendingIaslLine = iaslLine;
                        return;
                    }

                    BuildDiagnostic? diag = BuildDiagnosticParser.ParseLine(line, workspace, packagesPath, pendingIaslFile, pendingIaslLine);
                    if (diag != null)
                    {
                        diagnostics.Add(diag);
                        pendingIaslFile = null;
                        pendingIaslLine = 0;
                    }
                }
            }

            try
            {
                File.WriteAllText(runnerCmd, scriptContents, Encoding.ASCII);
                using var proc = new Process { StartInfo = startInfo };
                lock (BuildLock)
                {
                    _currentProcess = proc;
                }

                proc.OutputDataReceived += (s, e) => HandleLine(e.Data, isErrorStream: false);
                proc.ErrorDataReceived += (s, e) => HandleLine(e.Data, isErrorStream: true);

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();

                return proc.ExitCode == 0;
            }
            catch (Exception ex)
            {
                WriteLineThreadSafe(pane, $"Execution Exception: {ex.Message}", showTimestamp);
                return false;
            }
            finally
            {
                lock (BuildLock)
                {
                    _currentProcess = null;
                }

                TryDeleteTempFile(edkSetupLog);
                TryDeleteTempFile(runnerCmd);
            }
        }

        internal static string BuildRunnerScript(
            string workspace,
            string activeDsc,
            string? moduleInfArg,
            UefiArch arch,
            UefiBuildTarget buildTarget,
            int threadCount,
            bool isClean,
            bool isRebuild,
            string toolChainTag,
            string? edkSetupLogPath)
        {
            string moduleSwitch = !string.IsNullOrWhiteSpace(moduleInfArg) ? $" -m \"{moduleInfArg}\"" : string.Empty;
            string commonFlags = $"-p \"{activeDsc}\"{moduleSwitch} -a {arch} -t {toolChainTag} -b {buildTarget}";

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine($"cd /d \"{workspace}\" || exit /b 1");

            if (!string.IsNullOrWhiteSpace(edkSetupLogPath))
            {
                sb.AppendLine($"call edksetup.bat {toolChainTag} >\"{edkSetupLogPath}\" 2>&1");
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine($"  type \"{edkSetupLogPath}\"");
                sb.AppendLine("  exit /b 1");
                sb.AppendLine(")");
                sb.AppendLine("if not defined PYTHONPATH (");
                sb.AppendLine($"  type \"{edkSetupLogPath}\"");
                sb.AppendLine("  exit /b 1");
                sb.AppendLine(")");
            }

            if (isClean && !isRebuild)
            {
                sb.AppendLine($"call build clean {commonFlags}");
                sb.AppendLine("exit /b %ERRORLEVEL%");
            }
            else if (isRebuild)
            {
                sb.AppendLine($"call build clean {commonFlags}");
                sb.AppendLine("if errorlevel 1 exit /b %ERRORLEVEL%");
                sb.AppendLine($"call build {commonFlags} -n {threadCount}");
                sb.AppendLine("exit /b %ERRORLEVEL%");
            }
            else
            {
                sb.AppendLine($"call build {commonFlags} -n {threadCount}");
                sb.AppendLine("exit /b %ERRORLEVEL%");
            }

            return sb.ToString();
        }

        private static void TryDeleteTempFile(string? path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        internal static string BuildPackagesPath(string workspace, string activeDsc, string? moduleInfArg, string? packagesPathOption)
        {
            string workspaceFull = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var packageRoots = new List<string>();

            void TryAddExternalPackageRoot(string? fileOrDir)
            {
                if (string.IsNullOrWhiteSpace(fileOrDir) || !Path.IsPathRooted(fileOrDir))
                    return;

                string? dir = Directory.Exists(fileOrDir) ? fileOrDir : Path.GetDirectoryName(fileOrDir);
                if (string.IsNullOrWhiteSpace(dir))
                    return;

                string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(full, workspaceFull, StringComparison.OrdinalIgnoreCase) &&
                    !full.StartsWith(workspaceFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    !packageRoots.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    packageRoots.Add(full);
                }
            }

            TryAddExternalPackageRoot(activeDsc);
            TryAddExternalPackageRoot(moduleInfArg);
            if (!string.IsNullOrWhiteSpace(packagesPathOption))
            {
                foreach (string entry in packagesPathOption!.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string trimmed = entry.Trim();
                    if (trimmed.Length > 0 && !packageRoots.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                        packageRoots.Add(trimmed);
                }
            }

            return string.Join(";", packageRoots);
        }

        private static string? NormalizeModuleArgument(string? moduleInfPath, string workspace, string? packagesPath)
        {
            if (string.IsNullOrWhiteSpace(moduleInfPath))
                return null;

            string full = Path.GetFullPath(moduleInfPath!);
            foreach (string root in Edk2WorkspaceParser.EnumerateSearchRoots(workspace, packagesPath))
            {
                string rootWithSlash = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (full.StartsWith(rootWithSlash, StringComparison.OrdinalIgnoreCase))
                {
                    return full.Substring(rootWithSlash.Length).Replace('\\', '/');
                }
            }

            return full;
        }

        private static void ClearErrorList()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            EnsureErrorListProvider();
            _errorListProvider?.Tasks.Clear();
        }

        private static async Task PopulateErrorListAsync(List<BuildDiagnostic> diagnostics)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            EnsureErrorListProvider();
            if (_errorListProvider == null)
                return;

            _errorListProvider.SuspendRefresh();
            try
            {
                var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (BuildDiagnostic d in diagnostics)
                {
                    string key = $"{d.Severity}|{d.FilePath}|{d.Line}|{d.Code}|{d.Message}";
                    if (!dedup.Add(key))
                        continue;

                    var task = new ErrorTask
                    {
                        Category = TaskCategory.BuildCompile,
                        ErrorCategory = d.Severity switch
                        {
                            BuildDiagnosticSeverity.Warning => TaskErrorCategory.Warning,
                            BuildDiagnosticSeverity.Message => TaskErrorCategory.Message,
                            _ => TaskErrorCategory.Error
                        },
                        Text = string.IsNullOrEmpty(d.Code) ? d.Message : $"[{d.Code}] {d.Message}",
                        Document = d.FilePath ?? string.Empty,
                        Line = d.Line > 0 ? d.Line - 1 : 0,
                        Column = d.Column > 0 ? d.Column - 1 : 0
                    };
                    task.Navigate += OnErrorTaskNavigate;
                    _errorListProvider.Tasks.Add(task);
                }
            }
            finally
            {
                _errorListProvider.ResumeRefresh();
            }

            if (diagnostics.Any(d => d.Severity == BuildDiagnosticSeverity.Error))
            {
                _errorListProvider.Show();
            }
        }

        private static void EnsureErrorListProvider()
        {
            if (_errorListProvider != null || UefiPackage.Instance == null)
                return;

            _errorListProvider = new ErrorListProvider(UefiPackage.Instance)
            {
                ProviderName = "UEFI Dev Kit",
                ProviderGuid = new Guid("7E9F7236-E876-4849-B88B-B1786F1B5F58")
            };
        }

        private static void OnErrorTaskNavigate(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(sender is ErrorTask task) || string.IsNullOrWhiteSpace(task.Document) || !File.Exists(task.Document))
                return;

            try
            {
                if (UefiPackage.Instance != null)
                {
                    VsShellUtilities.OpenDocument(
                        UefiPackage.Instance,
                        task.Document,
                        Guid.Empty,
                        out _,
                        out _,
                        out IVsWindowFrame? frame);

                    if (frame != null)
                    {
                        frame.Show();
                        var textView = VsShellUtilities.GetTextView(frame);
                        if (textView != null && task.Line >= 0)
                        {
                            textView.SetCaretPos(task.Line, Math.Max(0, task.Column));
                            textView.CenterLines(task.Line, 1);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static void KillProcessTree(int pid)
        {
            try
            {
                using var killer = Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = $"/PID {pid} /T /F",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                killer?.WaitForExit(3000);
            }
            catch
            {
            }
        }

        private static void RaiseBuildStateChanged(bool isBuilding, bool? succeeded, string summary, int errors, int warnings)
        {
            BuildStateChanged?.Invoke(null, new BuildStatusEventArgs
            {
                IsBuilding = isBuilding,
                Succeeded = succeeded,
                Summary = summary,
                ErrorCount = errors,
                WarningCount = warnings
            });
        }

        internal static string? ResolveSolutionDirectory()
        {
            if (!ThreadHelper.CheckAccess())
                return null;

            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            if (dte?.Solution == null || string.IsNullOrWhiteSpace(dte.Solution.FullName))
                return null;

            return Path.GetDirectoryName(dte.Solution.FullName);
        }

        private static string[] CopyBuildOutputs(
            string workspace,
            string activeDsc,
            UefiArch arch,
            UefiBuildTarget buildTarget,
            string toolChainTag,
            string solutionDirectory,
            string? activeProjectName,
            string? moduleInfPath)
        {
            var messages = new List<string>();
            string moduleName = !string.IsNullOrWhiteSpace(moduleInfPath)
                ? Path.GetFileNameWithoutExtension(moduleInfPath!)
                : (!string.IsNullOrWhiteSpace(activeProjectName)
                    ? activeProjectName!
                    : Path.GetFileNameWithoutExtension(activeDsc));

            string buildRoot = ResolveOutputDirectory(workspace, activeDsc);
            string architectureDirectory = Path.Combine(
                buildRoot,
                $"{buildTarget}_{toolChainTag}",
                arch.ToString());
            string workspaceBuildDirectory = Path.Combine(workspace, "Build");

            string efiFileName = moduleName + ".efi";
            string? efiFile = FindArtifactFile(architectureDirectory, efiFileName, SearchOption.TopDirectoryOnly)
                              ?? FindArtifactFile(architectureDirectory, efiFileName, SearchOption.AllDirectories)
                              ?? FindArtifactFile(buildRoot, efiFileName, SearchOption.AllDirectories)
                              ?? FindArtifactFile(workspaceBuildDirectory, efiFileName, SearchOption.AllDirectories);
            if (efiFile == null)
            {
                messages.Add($"Warning: No EFI output named {efiFileName} was found under {architectureDirectory}");
                return messages.ToArray();
            }

            string configurationDirectory = char.ToUpperInvariant(buildTarget.ToString()[0]) +
                                            buildTarget.ToString().Substring(1).ToLowerInvariant();
            string destinationDirectory = Path.Combine(
                solutionDirectory,
                arch.ToString().ToLowerInvariant(),
                configurationDirectory);
            Directory.CreateDirectory(destinationDirectory);

            string? efiDirectory = Path.GetDirectoryName(efiFile);
            string[] artifactRoots = new[] { efiDirectory, architectureDirectory, buildRoot }
                .Where(root => !string.IsNullOrEmpty(root))
                .Select(root => root!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            string efiDestination = Path.Combine(destinationDirectory, Path.GetFileName(efiFile));
            if (!CopyArtifact(efiFile, efiDestination, messages))
                return messages.ToArray();

            string pdbFileName = moduleName + ".pdb";
            string pdbDestination = Path.Combine(destinationDirectory, pdbFileName);

            string? pdbFile = FindArtifactFromRoots(artifactRoots, pdbFileName)
                              ?? FindArtifactFile(workspaceBuildDirectory, pdbFileName, SearchOption.AllDirectories);

            if (pdbFile != null)
            {
                CopyArtifact(pdbFile, pdbDestination, messages);
            }
            else if (buildTarget == UefiBuildTarget.DEBUG)
            {
                messages.Add($"Warning: No PDB file was found for {moduleName}. Searched: {string.Join("; ", artifactRoots)}; {workspaceBuildDirectory}");
            }

            return messages.ToArray();
        }

        private static bool CopyArtifact(string sourceFile, string destination, List<string> messages)
        {
            string label = Path.GetExtension(sourceFile).TrimStart('.').ToUpperInvariant();

            try
            {
                if (!string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(sourceFile, destination, true);
                }

                messages.Add($"{label} output copied: {destination}");
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                messages.Add($"Warning: Could not copy {Path.GetFileName(sourceFile)} to {destination}: {ex.Message}");
                return false;
            }
        }

        private static string? FindArtifactFromRoots(IEnumerable<string> roots, string fileName)
        {
            foreach (string root in roots)
            {
                string? directMatch = FindArtifactFile(root, fileName, SearchOption.TopDirectoryOnly);
                if (directMatch != null)
                    return directMatch;
            }

            foreach (string root in roots)
            {
                string? nestedMatch = FindArtifactFile(root, fileName, SearchOption.AllDirectories);
                if (nestedMatch != null)
                    return nestedMatch;
            }

            return null;
        }

        private static string? FindArtifactFile(string? root, string fileName, SearchOption searchOption)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return null;

            try
            {
                return Directory.GetFiles(root, fileName, searchOption)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        internal static string? ResolveActiveProjectName()
        {
            if (!ThreadHelper.CheckAccess())
                return null;

            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            Array? activeProjects = dte?.ActiveSolutionProjects as Array;
            if (activeProjects == null || activeProjects.Length == 0)
                return null;

            return (activeProjects.GetValue(0) as EnvDTE.Project)?.Name;
        }

        internal static string? ResolveActiveProjectDsc()
        {
            if (!ThreadHelper.CheckAccess())
                return null;

            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            Array? activeProjects = dte?.ActiveSolutionProjects as Array;
            if (activeProjects == null || activeProjects.Length == 0)
                return null;

            var project = activeProjects.GetValue(0) as EnvDTE.Project;
            if (project == null || string.IsNullOrWhiteSpace(project.FullName))
                return null;

            string? projectDirectory = Path.GetDirectoryName(project.FullName);
            if (string.IsNullOrEmpty(projectDirectory) || !Directory.Exists(projectDirectory))
                return null;

            string projectDsc = Path.Combine(projectDirectory, project.Name + ".dsc");
            return File.Exists(projectDsc) ? projectDsc : null;
        }

        internal static string? ResolveActiveInfFile()
        {
            if (!ThreadHelper.CheckAccess())
                return null;

            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;

            string? activeDocPath = dte?.ActiveDocument?.FullName;
            string? fromDoc = Edk2WorkspaceParser.FindOwningInf(activeDocPath);
            if (fromDoc != null)
                return fromDoc;

            Array? activeProjects = dte?.ActiveSolutionProjects as Array;
            if (activeProjects != null && activeProjects.Length > 0 && activeProjects.GetValue(0) is EnvDTE.Project project && !string.IsNullOrWhiteSpace(project.FullName))
            {
                string? projDir = Path.GetDirectoryName(project.FullName);
                if (!string.IsNullOrEmpty(projDir))
                {
                    string candidate = Path.Combine(projDir, project.Name + ".inf");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            return null;
        }

        internal static string ResolveOutputDirectory(string workspace, string activeDsc)
        {
            string dscPath = Path.IsPathRooted(activeDsc)
                ? activeDsc
                : Path.Combine(workspace, activeDsc);
            if (File.Exists(dscPath))
            {
                string dscContents = File.ReadAllText(dscPath);
                Match outputDirectoryMatch = Regex.Match(
                    dscContents,
                    @"(?im)^\s*OUTPUT_DIRECTORY\s*=\s*(\S+)");
                if (outputDirectoryMatch.Success)
                {
                    string outputDirectory = outputDirectoryMatch.Groups[1].Value.Trim().Replace('/', Path.DirectorySeparatorChar);
                    return Path.IsPathRooted(outputDirectory)
                        ? outputDirectory
                        : Path.Combine(workspace, outputDirectory);
                }
            }

            return Path.Combine(workspace, "Build", Path.GetFileNameWithoutExtension(activeDsc));
        }

        public static string ResolveWorkspace(UefiOptionsPage options)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!string.IsNullOrWhiteSpace(options.Workspace) && Directory.Exists(options.Workspace))
                return options.Workspace;

            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            if (dte?.Solution != null && !string.IsNullOrEmpty(dte.Solution.FullName))
            {
                string? solDir = Path.GetDirectoryName(dte.Solution.FullName);
                if (!string.IsNullOrEmpty(solDir) && Directory.Exists(solDir))
                {
                    string? best = ToolEnvironmentService.FindBestEdk2Workspace(solDir);
                    return best ?? solDir;
                }
            }

            return options.Workspace;
        }
    }
}
