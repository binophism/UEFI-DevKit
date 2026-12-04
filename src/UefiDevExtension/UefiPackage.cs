using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using UefiDevExtension.Commands;
using UefiDevExtension.Options;
using UefiDevExtension.Services;
using UefiDevExtension.ToolWindows;
using Task = System.Threading.Tasks.Task;

[assembly: InternalsVisibleTo("UefiDevExtension.Tests")]

namespace UefiDevExtension
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideOptionPage(typeof(UefiOptionsPage), "UEFI Development", "General", 0, 0, true)]
    [ProvideProfile(typeof(UefiOptionsPage), "UEFI Development", "General", 106, 107, true)]
    [ProvideToolWindow(typeof(UefiToolWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids80.Outputwindow)]
    [ProvideUefiSnippets("C/C++", "UEFI Dev Kit", "Snippets")]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class UefiPackage : AsyncPackage
    {
        public const string PackageGuidString = "9260c634-8c77-4c31-98ee-1f0f4a8eb2c1";

        public static UefiPackage? Instance { get; private set; }

        internal static void RunFireAndForget(Func<Task> action, string faultEventName)
        {
            var jtf = Instance != null ? Instance.JoinableTaskFactory : ThreadHelper.JoinableTaskFactory;
            jtf.RunAsync(action).Task.FileAndForget(faultEventName);
        }

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            Instance = this;

            await base.InitializeAsync(cancellationToken, progress);

            // Switch to main thread for menu & command registration
            await this.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            await BuildCommands.InitializeAsync(this);
            await QemuCommand.InitializeAsync(this);
            await GuidGeneratorCommand.InitializeAsync(this);
            await OpenPromptCommand.InitializeAsync(this);
            await EditorContextCommands.InitializeAsync(this);

            try
            {
                string ws = UefiBuildService.ResolveWorkspace(UefiOptionsPage.Instance);
                if (!string.IsNullOrWhiteSpace(ws) && Directory.Exists(ws) &&
                    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WORKSPACE")))
                {
                    Environment.SetEnvironmentVariable("WORKSPACE", ws, EnvironmentVariableTarget.Process);
                }

                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NASM_PREFIX")))
                {
                    string? nasm = ToolEnvironmentService.FindNasmExecutable();
                    string? nasmDir = nasm != null ? Path.GetDirectoryName(nasm) : null;
                    if (!string.IsNullOrEmpty(nasmDir))
                    {
                        Environment.SetEnvironmentVariable("NASM_PREFIX", nasmDir!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, EnvironmentVariableTarget.Process);
                    }
                }

                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IASL_PREFIX")))
                {
                    string? iasl = ToolEnvironmentService.FindIaslExecutable();
                    string? iaslDir = iasl != null ? Path.GetDirectoryName(iasl) : null;
                    if (!string.IsNullOrEmpty(iaslDir))
                    {
                        Environment.SetEnvironmentVariable("IASL_PREFIX", iaslDir!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, EnvironmentVariableTarget.Process);
                    }
                }
            }
            catch
            {
            }
        }
    }
}
