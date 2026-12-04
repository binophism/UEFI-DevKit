using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using UefiDevExtension.Services;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Commands
{
    internal sealed class BuildCommands
    {
        public const int CmdIdBuild = 0x0100;
        public const int CmdIdRebuild = 0x0101;
        public const int CmdIdClean = 0x0102;
        public const int CmdIdBuildModule = 0x0109;
        public const int CmdIdCancelBuild = 0x010A;

        public static readonly Guid CommandSet = new Guid("a8e1b3d2-35c6-4e08-9df2-5d9c10825310");

        private readonly AsyncPackage _package;

        private BuildCommands(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            AddBuildCommand(commandService, CmdIdBuild, (s, e) => ExecuteBuild(false, false));
            AddBuildCommand(commandService, CmdIdRebuild, (s, e) => ExecuteBuild(true, true));
            AddBuildCommand(commandService, CmdIdClean, (s, e) => ExecuteBuild(true, false));

            var buildModuleCmd = new OleMenuCommand((s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                ExecuteBuildActiveModule();
            }, new CommandID(CommandSet, CmdIdBuildModule));
            buildModuleCmd.BeforeQueryStatus += (s, e) =>
            {
                if (s is OleMenuCommand cmd)
                {
                    cmd.Enabled = !UefiBuildService.IsBuilding;
                }
            };
            commandService.AddCommand(buildModuleCmd);

            var cancelCmd = new OleMenuCommand((s, e) => ExecuteCancelBuild(), new CommandID(CommandSet, CmdIdCancelBuild));
            cancelCmd.BeforeQueryStatus += (s, e) =>
            {
                if (s is OleMenuCommand cmd)
                {
                    cmd.Enabled = UefiBuildService.IsBuilding;
                }
            };
            commandService.AddCommand(cancelCmd);
        }

        private static void AddBuildCommand(OleMenuCommandService service, int cmdId, EventHandler handler)
        {
            var cmd = new OleMenuCommand(handler, new CommandID(CommandSet, cmdId));
            cmd.BeforeQueryStatus += (s, e) =>
            {
                if (s is OleMenuCommand menuCmd)
                {
                    menuCmd.Enabled = !UefiBuildService.IsBuilding;
                }
            };
            service.AddCommand(cmd);
        }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
            OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService != null)
            {
                _ = new BuildCommands(package, commandService);
            }
        }

        private void ExecuteBuild(bool isClean, bool isRebuild)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await UefiBuildService.RunBuildAsync(isClean, isRebuild);
            });
        }

        private void ExecuteBuildActiveModule()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? activeInf = EditorContextCommands.ResolveSelectedOrActiveInf() ?? UefiBuildService.ResolveActiveInfFile();
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                if (string.IsNullOrEmpty(activeInf))
                {
                    await UefiBuildService.WriteLineAsync("Warning: No active .inf module could be resolved from the current editor or project.");
                    await UefiBuildService.SetStatusBarAsync("UEFI: No active .inf module found");
                    return;
                }

                await UefiBuildService.RunModuleBuildAsync(activeInf!, isClean: false, isRebuild: false);
            });
        }

        private void ExecuteCancelBuild()
        {
            if (UefiBuildService.CancelBuild())
            {
                _ = _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await UefiBuildService.WriteLineAsync("Cancelling active UEFI build...");
                    await UefiBuildService.SetStatusBarAsync("UEFI: Cancelling build...");
                });
            }
        }
    }
}
