using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using UefiDevExtension.Options;
using UefiDevExtension.Services;
using UefiDevExtension.ToolWindows;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Commands
{
    internal sealed class OpenPromptCommand
    {
        public const int CmdIdOpenPrompt = 0x0106;
        public const int CmdIdToolWindow = 0x0107;
        public const int CmdIdOptions = 0x0108;

        public static readonly Guid CommandSet = new Guid("a8e1b3d2-35c6-4e08-9df2-5d9c10825310");

        private readonly AsyncPackage _package;

        private OpenPromptCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            commandService.AddCommand(new MenuCommand(ExecuteOpenPrompt, new CommandID(CommandSet, CmdIdOpenPrompt)));
            commandService.AddCommand(new MenuCommand(ExecuteOpenToolWindow, new CommandID(CommandSet, CmdIdToolWindow)));
            commandService.AddCommand(new MenuCommand(ExecuteOpenOptions, new CommandID(CommandSet, CmdIdOptions)));
        }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
            OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService != null)
            {
                _ = new OpenPromptCommand(package, commandService);
            }
        }

        internal static bool LaunchDeveloperShell(out string? errorMessage)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            errorMessage = null;

            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string edkSetup = Path.Combine(workspace, "edksetup.bat");

            var commands = new List<string>();
            if (Directory.Exists(workspace))
            {
                commands.Add($"cd /d \"{workspace}\"");
                commands.Add($"set \"WORKSPACE={workspace}\"");
            }

            if (!string.IsNullOrWhiteSpace(options.PackagesPath))
            {
                commands.Add($"set \"PACKAGES_PATH={options.PackagesPath}\"");
            }

            string? nasmExe = ToolEnvironmentService.FindNasmExecutable();
            if (nasmExe != null)
            {
                string? nasmDir = Path.GetDirectoryName(nasmExe);
                if (!string.IsNullOrEmpty(nasmDir))
                {
                    commands.Add($"set \"NASM_PREFIX={nasmDir!.TrimEnd(Path.DirectorySeparatorChar)}\\\"");
                    commands.Add($"set \"PATH={nasmDir};%PATH%\"");
                }
            }

            string? iaslExe = ToolEnvironmentService.FindIaslExecutable();
            if (iaslExe != null)
            {
                string? iaslDir = Path.GetDirectoryName(iaslExe);
                if (!string.IsNullOrEmpty(iaslDir))
                {
                    commands.Add($"set \"IASL_PREFIX={iaslDir!.TrimEnd(Path.DirectorySeparatorChar)}\\\"");
                    commands.Add($"set \"PATH={iaslDir};%PATH%\"");
                }
            }

            if (File.Exists(edkSetup))
            {
                commands.Add("call edksetup.bat");
            }

            string cmdArgs = commands.Count > 0
                ? $"/k \"{string.Join(" && ", commands)}\""
                : "/k";

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmdArgs,
                WorkingDirectory = Directory.Exists(workspace) ? workspace : Environment.CurrentDirectory,
                UseShellExecute = true
            };

            try
            {
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private void ExecuteOpenPrompt(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (LaunchDeveloperShell(out string? error))
                {
                    await UefiBuildService.SetStatusBarAsync("UEFI: Opened Developer Prompt");
                }
                else
                {
                    await UefiBuildService.WriteLineAsync($"Error opening shell: {error}");
                }
            });
        }

        private void ExecuteOpenToolWindow(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                ToolWindowPane? window = await _package.FindToolWindowAsync(typeof(UefiToolWindow), 0, true, _package.DisposalToken);
                if (window?.Frame is IVsWindowFrame frame)
                {
                    frame.Show();
                }
            });
        }

        private void ExecuteOpenOptions(object sender, EventArgs e)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                _package.ShowOptionPage(typeof(UefiOptionsPage));
            });
        }
    }
}
