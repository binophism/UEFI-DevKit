using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using UefiDevExtension.Services;
using Task = System.Threading.Tasks.Task;

namespace UefiDevExtension.Commands
{
    internal sealed class QemuCommand
    {
        public const int CommandId = 0x0103;
        public const int CmdIdRunQemuGdb = 0x010B;
        public const int CmdIdStopQemu = 0x010C;

        public static readonly Guid CommandSet = new Guid("a8e1b3d2-35c6-4e08-9df2-5d9c10825310");

        private readonly AsyncPackage _package;

        private QemuCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            commandService.AddCommand(new MenuCommand((s, e) => Launch(waitForGdb: false), new CommandID(CommandSet, CommandId)));
            commandService.AddCommand(new MenuCommand((s, e) => Launch(waitForGdb: true), new CommandID(CommandSet, CmdIdRunQemuGdb)));

            var stopCmd = new OleMenuCommand((s, e) => Stop(), new CommandID(CommandSet, CmdIdStopQemu));
            stopCmd.BeforeQueryStatus += (s, e) =>
            {
                if (s is OleMenuCommand cmd)
                {
                    cmd.Enabled = QemuRunnerService.IsQemuRunning;
                }
            };
            commandService.AddCommand(stopCmd);
        }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);
            OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService != null)
            {
                _ = new QemuCommand(package, commandService);
            }
        }

        private void Launch(bool waitForGdb)
        {
            _ = _package.JoinableTaskFactory.RunAsync(async () =>
            {
                await QemuRunnerService.LaunchQemuAsync(waitForGdb);
            });
        }

        private void Stop()
        {
            if (QemuRunnerService.StopQemu())
            {
                _ = _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await UefiBuildService.WriteLineAsync("Stopped running QEMU instance.");
                    await UefiBuildService.SetStatusBarAsync("UEFI: QEMU stopped");
                });
            }
        }
    }
}
