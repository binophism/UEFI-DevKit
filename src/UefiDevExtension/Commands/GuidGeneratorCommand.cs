using System;
using System.ComponentModel.Design;
using System.IO;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using UefiDevExtension.Services;
using UefiDevExtension.ToolWindows;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Commands
{
    internal sealed class GuidGeneratorCommand
    {
        public const int CmdIdGuidGenerator = 0x0104;
        public const int CmdIdInsertGuid = 0x0105;

        public static readonly Guid CommandSet = new Guid("a8e1b3d2-35c6-4e08-9df2-5d9c10825310");

        private readonly AsyncPackage _package;

        private GuidGeneratorCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            commandService.AddCommand(new MenuCommand(ExecuteOpenWindow, new CommandID(CommandSet, CmdIdGuidGenerator)));
            commandService.AddCommand(new MenuCommand(ExecuteInsertGuid, new CommandID(CommandSet, CmdIdInsertGuid)));
        }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
            OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService != null)
            {
                _ = new GuidGeneratorCommand(package, commandService);
            }
        }

        private void ExecuteOpenWindow(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                ToolWindowPane? window = await _package.FindToolWindowAsync(typeof(UefiToolWindow), 0, true, _package.DisposalToken);
                if (window is UefiToolWindow uefiWindow)
                {
                    uefiWindow.ShowGuidGeneratorTab();
                }
                if (window?.Frame is IVsWindowFrame frame)
                {
                    frame.Show();
                }
            });
        }

        private void ExecuteInsertGuid(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                object? service = await _package.GetServiceAsync(typeof(EnvDTE.DTE));
                Guid guid = Guid.NewGuid();

                if (service is EnvDTE.DTE dte && dte.ActiveDocument?.Selection is EnvDTE.TextSelection textSelection)
                {
                    string docPath = dte.ActiveDocument.FullName ?? string.Empty;
                    string currentLine = string.Empty;
                    try
                    {
                        var lineStart = textSelection.ActivePoint.CreateEditPoint();
                        lineStart.StartOfLine();
                        currentLine = lineStart.GetLines(textSelection.ActivePoint.Line, textSelection.ActivePoint.Line + 1);
                    }
                    catch
                    {
                    }

                    string textToInsert = FormatContextAwareGuid(docPath, currentLine, guid);
                    textSelection.Insert(textToInsert);
                    await UefiBuildService.SetStatusBarAsync($"UEFI: Inserted GUID {guid:D}");
                }
                else
                {
                    Clipboard.SetText(GuidHelper.FormatCStruct(guid));
                    await UefiBuildService.SetStatusBarAsync("UEFI: No active editor. Copied GUID to clipboard.");
                }
            });
        }

        internal static string FormatContextAwareGuid(string documentPath, string currentLine, Guid guid)
        {
            string ext = Path.GetExtension(documentPath);
            if (string.Equals(ext, ".inf", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".dsc", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".fdf", StringComparison.OrdinalIgnoreCase))
            {
                return GuidHelper.FormatRegistry(guid);
            }

            if (string.Equals(ext, ".dec", StringComparison.OrdinalIgnoreCase))
            {
                if (currentLine.IndexOf("PACKAGE_GUID", StringComparison.OrdinalIgnoreCase) >= 0)
                    return GuidHelper.FormatRegistry(guid);
                return GuidHelper.FormatCStruct(guid);
            }

            return GuidHelper.FormatCStruct(guid);
        }
    }
}
