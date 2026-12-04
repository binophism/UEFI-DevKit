using System;
using System.ComponentModel.Design;
using System.IO;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using UefiDevExtension.Options;
using UefiDevExtension.Services;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Commands
{
    internal sealed class EditorContextCommands
    {
        public const int CmdIdOpenReferencedFile = 0x010D;
        public const int CmdIdSetActiveDsc = 0x010E;

        public static readonly Guid CommandSet = new Guid("a8e1b3d2-35c6-4e08-9df2-5d9c10825310");

        private readonly AsyncPackage _package;

        private EditorContextCommands(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            commandService.AddCommand(new MenuCommand(ExecuteOpenReferencedFile, new CommandID(CommandSet, CmdIdOpenReferencedFile)));

            var setDscCmd = new OleMenuCommand(ExecuteSetActiveDsc, new CommandID(CommandSet, CmdIdSetActiveDsc));
            setDscCmd.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (s is OleMenuCommand cmd)
                {
                    string? dsc = ResolveSelectedOrActiveFile(".dsc");
                    cmd.Visible = !string.IsNullOrEmpty(dsc);
                    cmd.Enabled = cmd.Visible;
                }
            };
            commandService.AddCommand(setDscCmd);
        }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
            OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService != null)
            {
                _ = new EditorContextCommands(package, commandService);
            }
        }

        internal static string? ResolveSelectedOrActiveInf()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? selectedInf = ResolveSelectedOrActiveFile(".inf");
            if (selectedInf != null)
                return selectedInf;

            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            string? selected = GetSingleSelectedSolutionItemPath(dte);
            return selected != null ? Edk2WorkspaceParser.FindOwningInf(selected) : null;
        }

        internal static string? ResolveSelectedOrActiveFile(string extension)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            string? selected = GetSingleSelectedSolutionItemPath(dte);
            if (!string.IsNullOrEmpty(selected) && selected!.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                return selected;

            string? activeDoc = dte?.ActiveDocument?.FullName;
            if (!string.IsNullOrEmpty(activeDoc) && activeDoc!.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                return activeDoc;

            return null;
        }

        private static string? GetSingleSelectedSolutionItemPath(EnvDTE.DTE? dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (dte?.SelectedItems == null || dte.SelectedItems.Count != 1)
                return null;

            try
            {
                EnvDTE.SelectedItem item = dte.SelectedItems.Item(1);
                EnvDTE.ProjectItem? projItem = item?.ProjectItem;
                if (projItem != null && projItem.FileCount > 0)
                {
                    return projItem.FileNames[1];
                }
            }
            catch
            {
            }

            return null;
        }

        private void ExecuteOpenReferencedFile(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                object? service = await _package.GetServiceAsync(typeof(EnvDTE.DTE));
                if (!(service is EnvDTE.DTE dte) || dte.ActiveDocument?.Selection is not EnvDTE.TextSelection selection)
                {
                    await UefiBuildService.SetStatusBarAsync("UEFI: No active editor line to inspect.");
                    return;
                }

                string docPath = dte.ActiveDocument.FullName ?? string.Empty;
                string? currentDir = !string.IsNullOrEmpty(docPath) ? Path.GetDirectoryName(docPath) : null;

                int lineNo = selection.ActivePoint.Line;
                int column = Math.Max(0, selection.ActivePoint.LineCharOffset - 1);
                var editPoint = selection.ActivePoint.CreateEditPoint();
                editPoint.StartOfLine();
                string lineText = editPoint.GetLines(lineNo, lineNo + 1);

                string? rawPath = Edk2WorkspaceParser.ExtractPathFromLine(lineText, column);
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    await UefiBuildService.SetStatusBarAsync("UEFI: No EDK II file reference found on the current line.");
                    return;
                }

                var options = UefiOptionsPage.Instance;
                string workspace = UefiBuildService.ResolveWorkspace(options);
                string? resolved = Edk2WorkspaceParser.ResolveEdk2Path(rawPath, workspace, options.PackagesPath, currentDir);

                if (resolved == null || !File.Exists(resolved))
                {
                    await UefiBuildService.WriteLineAsync($"Could not resolve EDK II path '{rawPath}' under WORKSPACE '{workspace}'.");
                    await UefiBuildService.SetStatusBarAsync($"UEFI: Could not find '{rawPath}'");
                    return;
                }

                VsShellUtilities.OpenDocument(_package, resolved, Guid.Empty, out _, out _, out IVsWindowFrame? frame);
                frame?.Show();
                await UefiBuildService.SetStatusBarAsync($"UEFI: Opened {Path.GetFileName(resolved)}");
            });
        }

        private void ExecuteSetActiveDsc(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                string? dscPath = ResolveSelectedOrActiveFile(".dsc");
                if (string.IsNullOrEmpty(dscPath))
                    return;

                var options = UefiOptionsPage.Instance;
                string workspace = UefiBuildService.ResolveWorkspace(options);
                string valueToStore = dscPath!;
                string wsWithSlash = workspace.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (!string.IsNullOrEmpty(workspace) && valueToStore.StartsWith(wsWithSlash, StringComparison.OrdinalIgnoreCase))
                {
                    valueToStore = valueToStore.Substring(wsWithSlash.Length).Replace('\\', '/');
                }

                options.ActiveDsc = valueToStore;
                options.SaveSettingsToStorage();
                UefiOptionsPage.NotifySettingsChanged();
                await UefiBuildService.SetStatusBarAsync($"UEFI: Active DSC set to {valueToStore}");
            });
        }
    }
}
