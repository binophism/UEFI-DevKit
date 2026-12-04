using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Win32;
using UefiDevExtension.Commands;
using UefiDevExtension.Options;
using UefiDevExtension.Services;

namespace UefiDevExtension.ToolWindows
{
    public partial class UefiToolWindowControl : UserControl
    {
        public enum ToolTab
        {
            BuildRun,
            Explorer,
            GuidLab
        }

        private sealed class ExplorerRowItem
        {
            public string DisplayTitle { get; set; } = string.Empty;
            public string Subtitle { get; set; } = string.Empty;
            public string? ResolvedPath { get; set; }
            public bool Exists { get; set; }
            public bool IsInclude { get; set; }
            public bool IsBuildableModule => Exists && !IsInclude;
        }

        private const double TwoColumnMinWidth = 760;
        private const string CopyGlyph = "\uE8C8";
        private const string CopiedGlyph = "\uE73E";

        private enum StatusKind { Success, Warning, Error, Neutral }

        private Guid _currentGuid = Guid.NewGuid();
        private bool _isInitializing = true;
        private bool _guidGenerated;
        private bool? _isTwoColumn;
        private readonly List<ExplorerRowItem> _allExplorerItems = new List<ExplorerRowItem>();
        private string? _resolvedActiveDscFullPath;

        public UefiToolWindowControl()
        {
            InitializeComponent();
            Loaded += UefiToolWindowControl_Loaded;
            Unloaded += UefiToolWindowControl_Unloaded;
            SizeChanged += (_, __) => UpdateLayoutMode();
        }

        public void SelectTab(ToolTab tab)
        {
            switch (tab)
            {
                case ToolTab.Explorer:
                    ExplorerTabRadio.IsChecked = true;
                    break;
                case ToolTab.GuidLab:
                    GuidTabRadio.IsChecked = true;
                    break;
                default:
                    BuildTabRadio.IsChecked = true;
                    break;
            }
        }

        private void NavTab_Checked(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (BuildTabPanel == null || ExplorerTabPanel == null || GuidTabPanel == null)
                return;

            BuildTabPanel.Visibility = BuildTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ExplorerTabPanel.Visibility = ExplorerTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            GuidTabPanel.Visibility = GuidTabRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            if (ExplorerTabRadio.IsChecked == true && _allExplorerItems.Count == 0)
            {
                StartExplorerRefresh();
            }
        }

        private void UefiToolWindowControl_Loaded(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _isInitializing = true;
            LoadOptions();
            if (!_guidGenerated)
            {
                GenerateNewGuid();
                _guidGenerated = true;
            }
            UpdateBuildAndQemuButtons(UefiBuildService.IsBuilding, QemuRunnerService.IsQemuRunning);
            StartDiagnosticsRefresh();
            _isInitializing = false;

            UefiOptionsPage.SettingsChanged -= OnSettingsChanged;
            UefiOptionsPage.SettingsChanged += OnSettingsChanged;
            UefiBuildService.BuildStateChanged -= OnBuildStateChanged;
            UefiBuildService.BuildStateChanged += OnBuildStateChanged;
            QemuRunnerService.QemuStateChanged -= OnQemuStateChanged;
            QemuRunnerService.QemuStateChanged += OnQemuStateChanged;
        }

        private void UefiToolWindowControl_Unloaded(object sender, RoutedEventArgs e)
        {
            UefiOptionsPage.SettingsChanged -= OnSettingsChanged;
            UefiBuildService.BuildStateChanged -= OnBuildStateChanged;
            QemuRunnerService.QemuStateChanged -= OnQemuStateChanged;
        }

        private void OnSettingsChanged(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _isInitializing = true;
            try
            {
                LoadOptions();
                StartDiagnosticsRefresh();
                if (ExplorerTabRadio.IsChecked == true)
                {
                    StartExplorerRefresh();
                }
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void OnBuildStateChanged(object sender, BuildStatusEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                UpdateBuildAndQemuButtons(e.IsBuilding, QemuRunnerService.IsQemuRunning);
                if (e.IsBuilding)
                {
                    SetStatus(BuildStateDot, BuildStateText, StatusKind.Neutral, e.Summary);
                }
                else if (e.Succeeded == true)
                {
                    SetStatus(BuildStateDot, BuildStateText, e.WarningCount > 0 ? StatusKind.Warning : StatusKind.Success, e.Summary);
                }
                else
                {
                    SetStatus(BuildStateDot, BuildStateText, StatusKind.Error, e.Summary);
                }
            }, "UefiDevKit/BuildStateChanged");
        }

        private void OnQemuStateChanged(object sender, bool isRunning)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                UpdateBuildAndQemuButtons(UefiBuildService.IsBuilding, isRunning);
            }, "UefiDevKit/QemuStateChanged");
        }

        private void UpdateBuildAndQemuButtons(bool isBuilding, bool isQemuRunning)
        {
            BuildButton.IsEnabled = !isBuilding;
            BuildModuleButton.IsEnabled = !isBuilding;
            RebuildButton.IsEnabled = !isBuilding;
            CleanButton.IsEnabled = !isBuilding;
            CancelBuildButton.IsEnabled = isBuilding;
            StopQemuButton.IsEnabled = isQemuRunning;
        }

        private void UpdateLayoutMode()
        {
            bool twoColumn = ActualWidth >= TwoColumnMinWidth;
            if (_isTwoColumn == twoColumn)
                return;
            _isTwoColumn = twoColumn;

            GutterColumn.Width = new GridLength(twoColumn ? 14 : 0);
            RightColumn.Width = twoColumn ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(SecondaryStack, twoColumn ? 0 : 1);
            Grid.SetColumn(SecondaryStack, twoColumn ? 2 : 0);
        }

        private Brush GetStatusBrush(StatusKind kind) => (Brush)FindResource(kind switch
        {
            StatusKind.Success => "Uefi.SuccessBrush",
            StatusKind.Warning => "Uefi.WarningBrush",
            StatusKind.Neutral => "Uefi.NeutralBrush",
            _ => "Uefi.ErrorBrush"
        });

        private static string GetStatusGlyph(StatusKind kind) => kind switch
        {
            StatusKind.Success => "\uE73E",
            StatusKind.Warning => "\uE7BA",
            _ => "\uE711"
        };

        private void SetStatus(System.Windows.Shapes.Ellipse dot, TextBlock text, StatusKind kind, string message, string? detail = null)
        {
            dot.Fill = GetStatusBrush(kind);
            text.Text = message;
            text.ToolTip = detail ?? message;
        }

        private void ApplyProbeResult(System.Windows.Shapes.Ellipse dot, TextBlock text, ToolProbeResult probe)
        {
            StatusKind kind = probe.IsAvailable
                ? StatusKind.Success
                : (probe.IsWarning ? StatusKind.Warning : StatusKind.Error);
            SetStatus(dot, text, kind, probe.Summary, probe.Detail);
        }

        private void ShowWorkspaceFeedback(StatusKind kind, string message)
        {
            Color color = ((SolidColorBrush)GetStatusBrush(kind)).Color;
            WorkspaceFeedback.BorderBrush = new SolidColorBrush(color) { Opacity = 0.55 };
            WorkspaceFeedback.Background = new SolidColorBrush(color) { Opacity = 0.12 };
            WorkspaceFeedbackIcon.Text = GetStatusGlyph(kind);
            WorkspaceFeedbackIcon.Foreground = new SolidColorBrush(color);
            WorkspaceFeedbackText.Text = message;
            WorkspaceFeedback.Visibility = Visibility.Visible;
        }

        private void LoadOptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var options = UefiOptionsPage.Instance;

            ToolchainTextBox.Text = options.ToolChainTag;
            DscTextBox.Text = options.ActiveDsc;

            string ws = options.Workspace;
            if (string.IsNullOrWhiteSpace(ws) || !Directory.Exists(ws))
            {
                string? detected = ToolEnvironmentService.FindBestEdk2Workspace(UefiBuildService.ResolveSolutionDirectory());
                if (detected != null)
                {
                    ws = detected;
                }
            }
            WorkspacePathTextBox.Text = ws;

            foreach (ComboBoxItem item in ArchComboBox.Items)
            {
                if (string.Equals(item.Content?.ToString(), options.Architecture.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    ArchComboBox.SelectedItem = item;
                    break;
                }
            }

            foreach (ComboBoxItem item in TargetComboBox.Items)
            {
                if (string.Equals(item.Content?.ToString(), options.BuildTarget.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    TargetComboBox.SelectedItem = item;
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ Workspace

        private void BrowseWorkspace_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.Description = "Select EDK II Root Folder (containing MdePkg and edksetup.bat)";
            if (Directory.Exists(WorkspacePathTextBox.Text.Trim()))
            {
                dlg.SelectedPath = WorkspacePathTextBox.Text.Trim();
            }
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                WorkspacePathTextBox.Text = dlg.SelectedPath;
            }
        }

        private void AutoDetect_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? found = ToolEnvironmentService.FindBestEdk2Workspace(UefiBuildService.ResolveSolutionDirectory());
            if (found != null)
            {
                WorkspacePathTextBox.Text = found;
                ShowWorkspaceFeedback(StatusKind.Success, $"Found EDK II at {found}. Select Apply & fix headers to save and configure IntelliSense.");
                return;
            }
            ShowWorkspaceFeedback(StatusKind.Warning, "No EDK II checkout was found in the usual locations. Use the folder button to pick it.");
        }

        private void SetWorkspace_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string path = WorkspacePathTextBox.Text.Trim();
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                ShowWorkspaceFeedback(StatusKind.Error, "This folder does not exist. Pick the EDK II root with the folder button, or try Auto-detect.");
                return;
            }

            bool looksLikeEdk2 = Directory.Exists(Path.Combine(path, "MdePkg"));

            var options = UefiOptionsPage.Instance;
            options.Workspace = path;
            options.SaveSettingsToStorage();

            try
            {
                Environment.SetEnvironmentVariable("WORKSPACE", path, EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable("WORKSPACE", path, EnvironmentVariableTarget.User);
            }
            catch { }

            string? solutionDir = UefiBuildService.ResolveSolutionDirectory();
            int updatedProjects = IntelliSenseService.ConfigureSolutionProjects(
                solutionDir,
                path,
                options.PackagesPath,
                options.Architecture);

            StartDiagnosticsRefresh();

            string msg = $"WORKSPACE set to {path}.";
            if (updatedProjects > 0)
            {
                msg += $" IntelliSense include paths & defines updated in {updatedProjects} project(s).";
            }

            if (looksLikeEdk2)
                ShowWorkspaceFeedback(StatusKind.Success, msg);
            else
                ShowWorkspaceFeedback(StatusKind.Warning, msg + " MdePkg is not in this folder, so it may not be the EDK II root.");

            UefiPackage.RunFireAndForget(async () =>
            {
                await UefiBuildService.WriteLineAsync($"[UEFI Extension] WORKSPACE configured: {path}");
                await UefiBuildService.SetStatusBarAsync($"UEFI: Workspace configured -> {path}");
            }, "UefiDevKit/SetWorkspaceLog");
        }

        // ------------------------------------------------------------------ Diagnostics

        private void StartDiagnosticsRefresh()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string toolchainHint = options.ToolChainTag;
            string qemuHint = options.QemuPath;
            string ovmfHint = options.OvmfBiosPath;
            UefiArch arch = options.Architecture;

            var dte = Package.GetGlobalService(typeof(SDTE)) as EnvDTE.DTE;
            string? vsVersion = dte?.Version;

            UefiPackage.RunFireAndForget(async () =>
            {
                EnvironmentDiagnostics diag = await Task.Run(() =>
                    ToolEnvironmentService.InspectEnvironment(workspace, toolchainHint, vsVersion, qemuHint, ovmfHint, arch));

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                ApplyProbeResult(WorkspaceStatusDot, WorkspaceStatusText, diag.Workspace);
                ApplyProbeResult(ToolchainStatusDot, ToolchainStatusText, diag.Toolchain);
                ApplyProbeResult(NasmStatusDot, NasmStatusText, diag.Nasm);
                ApplyProbeResult(IaslStatusDot, IaslStatusText, diag.Iasl);
                ApplyProbeResult(PythonStatusDot, PythonStatusText, diag.Python);
                ApplyProbeResult(QemuStatusDot, QemuStatusText, diag.Qemu);
                ApplyProbeResult(OvmfStatusDot, OvmfStatusText, diag.Firmware);
            }, "UefiDevKit/RefreshDiagnostics");
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartDiagnosticsRefresh();
        }

        // ------------------------------------------------------------------ Explorer

        private void StartExplorerRefresh()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string packagesPath = options.PackagesPath;
            string activeDsc = UefiBuildService.ResolveActiveProjectDsc() ?? options.ActiveDsc;
            string? resolvedDsc = Edk2WorkspaceParser.ResolveEdk2Path(activeDsc, workspace, packagesPath);
            _resolvedActiveDscFullPath = resolvedDsc;

            if (string.IsNullOrEmpty(resolvedDsc) || !File.Exists(resolvedDsc))
            {
                ExplorerPlatformNameText.Text = string.IsNullOrWhiteSpace(activeDsc) ? "No Active DSC" : activeDsc;
                ExplorerPlatformMetaText.Text = "DSC file was not found under the configured workspace.";
                ExplorerCountsText.Text = string.Empty;
                _allExplorerItems.Clear();
                ExplorerComponentsList.ItemsSource = null;
                return;
            }

            ExplorerPlatformMetaText.Text = "Parsing DSC…";
            UefiPackage.RunFireAndForget(async () =>
            {
                Edk2DscModel model = await Task.Run(() =>
                    Edk2WorkspaceParser.ParseDsc(resolvedDsc!, workspace, packagesPath));

                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                ExplorerPlatformNameText.Text = string.IsNullOrWhiteSpace(model.PlatformName)
                    ? Path.GetFileNameWithoutExtension(resolvedDsc!)
                    : model.PlatformName;

                var metaParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(model.SupportedArchitectures))
                    metaParts.Add($"Arch: {model.SupportedArchitectures}");
                if (!string.IsNullOrWhiteSpace(model.OutputDirectory))
                    metaParts.Add($"Out: {model.OutputDirectory}");
                if (!string.IsNullOrWhiteSpace(model.FlashDefinition))
                    metaParts.Add($"FDF: {model.FlashDefinition}");
                ExplorerPlatformMetaText.Text = metaParts.Count > 0 ? string.Join(" · ", metaParts) : resolvedDsc;

                _allExplorerItems.Clear();
                foreach (Edk2ModuleReference comp in model.Components)
                {
                    _allExplorerItems.Add(new ExplorerRowItem
                    {
                        DisplayTitle = comp.DisplayName,
                        Subtitle = comp.RelativePath + (comp.Exists ? string.Empty : "  (missing)"),
                        ResolvedPath = comp.ResolvedPath,
                        Exists = comp.Exists,
                        IsInclude = false
                    });
                }

                foreach (Edk2IncludeReference inc in model.Includes)
                {
                    _allExplorerItems.Add(new ExplorerRowItem
                    {
                        DisplayTitle = $"!include {Path.GetFileName(inc.RawPath)}",
                        Subtitle = inc.RawPath + (inc.Exists ? string.Empty : "  (missing)"),
                        ResolvedPath = inc.ResolvedPath,
                        Exists = inc.Exists,
                        IsInclude = true
                    });
                }

                ApplyExplorerFilter();
            }, "UefiDevKit/RefreshExplorer");
        }

        private void ApplyExplorerFilter()
        {
            string filter = ExplorerFilterTextBox.Text.Trim();
            List<ExplorerRowItem> visible = string.IsNullOrEmpty(filter)
                ? _allExplorerItems
                : _allExplorerItems.Where(i =>
                    i.DisplayTitle.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    i.Subtitle.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            int modCount = visible.Count(i => !i.IsInclude);
            int incCount = visible.Count(i => i.IsInclude);
            ExplorerCountsText.Text = $"{modCount} component(s), {incCount} include(s)";
            ExplorerComponentsList.ItemsSource = visible;
        }

        private void ExplorerFilterTextBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyExplorerFilter();

        private void RefreshExplorer_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartExplorerRefresh();
        }

        private void OpenActiveDsc_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!string.IsNullOrEmpty(_resolvedActiveDscFullPath) && File.Exists(_resolvedActiveDscFullPath))
            {
                OpenDocumentInVs(_resolvedActiveDscFullPath!);
            }
        }

        private void OpenBuildOutput_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string activeDsc = UefiBuildService.ResolveActiveProjectDsc() ?? options.ActiveDsc;
            string outDir = UefiBuildService.ResolveOutputDirectory(workspace, activeDsc);
            if (!Directory.Exists(outDir))
            {
                outDir = Path.Combine(workspace, "Build");
            }

            if (Directory.Exists(outDir))
            {
                Process.Start(new ProcessStartInfo { FileName = outDir, UseShellExecute = true });
            }
        }

        private void ExplorerOpenItem_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (sender is Button btn && btn.Tag is string path && File.Exists(path))
            {
                OpenDocumentInVs(path);
            }
        }

        private void ExplorerBuildModule_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string path && File.Exists(path))
            {
                UefiPackage.RunFireAndForget(async () =>
                {
                    await UefiBuildService.RunModuleBuildAsync(path);
                }, "UefiDevKit/ExplorerBuildModule");
            }
        }

        private static void OpenDocumentInVs(string filePath)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (UefiPackage.Instance == null || !File.Exists(filePath))
                return;

            VsShellUtilities.OpenDocument(UefiPackage.Instance, filePath, Guid.Empty, out _, out _, out IVsWindowFrame? frame);
            frame?.Show();
        }

        // ------------------------------------------------------------------ GUID Lab

        private void GenerateNewGuid()
        {
            _currentGuid = Guid.NewGuid();
            UpdateGuidDisplays();
        }

        private void UpdateGuidDisplays()
        {
            string name = GuidNameTextBox.Text.Trim();
            CStructTextBox.Text = GuidHelper.FormatCStruct(_currentGuid);
            CGlobalTextBox.Text = GuidHelper.FormatCGlobalDefinition(name, _currentGuid);
            CHeaderTextBox.Text = GuidHelper.FormatCHeader(name, _currentGuid);
            DecFormatTextBox.Text = GuidHelper.FormatDecDeclaration(name, _currentGuid);
            RegistryTextBox.Text = GuidHelper.FormatRegistry(_currentGuid);
        }

        private void GenerateGuid_Click(object sender, RoutedEventArgs e)
        {
            GuidImportErrorText.Visibility = Visibility.Collapsed;
            GenerateNewGuid();
        }

        private void ParseGuid_Click(object sender, RoutedEventArgs e)
        {
            string input = GuidImportTextBox.Text.Trim();
            if (GuidHelper.TryParseGuid(input, out Guid parsed))
            {
                _currentGuid = parsed;
                GuidImportErrorText.Visibility = Visibility.Collapsed;
                UpdateGuidDisplays();
            }
            else
            {
                GuidImportErrorText.Text = "Could not parse GUID. Paste a UUID (xxxxxxxx-xxxx-...) or C struct ({ 0x..., ... }).";
                GuidImportErrorText.Visibility = Visibility.Visible;
            }
        }

        private void GuidNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitializing)
            {
                UpdateGuidDisplays();
            }
        }

        private void CopyCStruct_Click(object sender, RoutedEventArgs e) => CopyToClipboard(sender, CStructTextBox.Text);
        private void CopyCGlobal_Click(object sender, RoutedEventArgs e) => CopyToClipboard(sender, CGlobalTextBox.Text);
        private void CopyCHeader_Click(object sender, RoutedEventArgs e) => CopyToClipboard(sender, CHeaderTextBox.Text);
        private void CopyDecFormat_Click(object sender, RoutedEventArgs e) => CopyToClipboard(sender, DecFormatTextBox.Text);
        private void CopyRegistry_Click(object sender, RoutedEventArgs e) => CopyToClipboard(sender, RegistryTextBox.Text);

        private void InsertCStruct_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(CStructTextBox.Text);
        private void InsertCGlobal_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(CGlobalTextBox.Text);
        private void InsertCHeader_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(CHeaderTextBox.Text);
        private void InsertDecFormat_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(DecFormatTextBox.Text);
        private void InsertRegistry_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(RegistryTextBox.Text);
        private void InsertAtCaret_Click(object sender, RoutedEventArgs e) => InsertTextAtCaret(CStructTextBox.Text);

        private static void CopyToClipboard(object sender, string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return;
            }

            if (sender is Button button)
            {
                button.Content = CopiedGlyph;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
                timer.Tick += (_, __) =>
                {
                    timer.Stop();
                    button.Content = CopyGlyph;
                };
                timer.Start();
            }
        }

        private void InsertTextAtCaret(string text)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                object? service = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(EnvDTE.DTE));
                if (service is EnvDTE.DTE dte && dte.ActiveDocument?.Selection is EnvDTE.TextSelection textSelection)
                {
                    textSelection.Insert(text);
                    await UefiBuildService.SetStatusBarAsync($"UEFI: Inserted GUID {_currentGuid:D}");
                }
                else
                {
                    try
                    {
                        Clipboard.SetText(text);
                        await UefiBuildService.SetStatusBarAsync("UEFI: Copied GUID to clipboard");
                    }
                    catch { }
                }
            }, "UefiDevKit/InsertTextAtCaret");
        }

        // ------------------------------------------------------------------ Build / QEMU Settings & Actions

        private void ArchComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ArchComboBox.SelectedItem is ComboBoxItem item && Enum.TryParse(item.Content.ToString(), out UefiArch arch))
            {
                UefiOptionsPage.Instance.Architecture = arch;
                UefiOptionsPage.Instance.SaveSettingsToStorage();
                StartDiagnosticsRefresh();
            }
        }

        private void TargetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            ThreadHelper.ThrowIfNotOnUIThread();
            if (TargetComboBox.SelectedItem is ComboBoxItem item && Enum.TryParse(item.Content.ToString(), out UefiBuildTarget target))
            {
                UefiOptionsPage.Instance.BuildTarget = target;
                UefiOptionsPage.Instance.SaveSettingsToStorage();
            }
        }

        private void ToolchainTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            ThreadHelper.ThrowIfNotOnUIThread();
            UefiOptionsPage.Instance.ToolChainTag = ToolchainTextBox.Text.Trim();
            UefiOptionsPage.Instance.SaveSettingsToStorage();
        }

        private void DscTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            ThreadHelper.ThrowIfNotOnUIThread();
            UefiOptionsPage.Instance.ActiveDsc = DscTextBox.Text.Trim();
            UefiOptionsPage.Instance.SaveSettingsToStorage();
        }

        private void BrowseDsc_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dlg = new OpenFileDialog
            {
                Filter = "EDK II Platform DSC (*.dsc)|*.dsc|All Files (*.*)|*.*",
                Title = "Select EDK II Platform DSC File"
            };

            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            if (Directory.Exists(workspace))
            {
                dlg.InitialDirectory = workspace;
            }

            if (dlg.ShowDialog() == true)
            {
                string path = dlg.FileName;
                if (!string.IsNullOrEmpty(workspace) && path.StartsWith(workspace, StringComparison.OrdinalIgnoreCase))
                {
                    path = path.Substring(workspace.Length).TrimStart('\\', '/');
                }
                DscTextBox.Text = path;
                options.ActiveDsc = path;
                options.SaveSettingsToStorage();
                StartExplorerRefresh();
            }
        }

        private void Build_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await UefiBuildService.RunBuildAsync(false, false);
            }, "UefiDevKit/Build");
        }

        private void BuildModule_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? inf = EditorContextCommands.ResolveSelectedOrActiveInf() ?? UefiBuildService.ResolveActiveInfFile();
            UefiPackage.RunFireAndForget(async () =>
            {
                if (string.IsNullOrEmpty(inf))
                {
                    await UefiBuildService.WriteLineAsync("Warning: Open a .c or .inf file (or select a project) to build a single module.");
                    return;
                }
                await UefiBuildService.RunModuleBuildAsync(inf!);
            }, "UefiDevKit/BuildModule");
        }

        private void Rebuild_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await UefiBuildService.RunBuildAsync(true, true);
            }, "UefiDevKit/Rebuild");
        }

        private void Clean_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await UefiBuildService.RunBuildAsync(true, false);
            }, "UefiDevKit/Clean");
        }

        private void CancelBuild_Click(object sender, RoutedEventArgs e)
        {
            UefiBuildService.CancelBuild();
        }

        private void Qemu_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await QemuRunnerService.LaunchQemuAsync(waitForGdb: false);
            }, "UefiDevKit/RunQemu");
        }

        private void QemuGdb_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await QemuRunnerService.LaunchQemuAsync(waitForGdb: true);
            }, "UefiDevKit/RunQemuGdb");
        }

        private void StopQemu_Click(object sender, RoutedEventArgs e)
        {
            QemuRunnerService.StopQemu();
        }

        private void OpenShell_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!OpenPromptCommand.LaunchDeveloperShell(out string? error))
            {
                ShowWorkspaceFeedback(StatusKind.Error, $"Could not start Developer Shell: {error}");
            }
        }

        private void OpenRunDisk_Click(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var options = UefiOptionsPage.Instance;
            string workspace = UefiBuildService.ResolveWorkspace(options);
            string fatDir = !string.IsNullOrWhiteSpace(options.VirtualFatDir)
                ? options.VirtualFatDir
                : Path.Combine(Directory.Exists(workspace) ? workspace : (UefiBuildService.ResolveSolutionDirectory() ?? Environment.CurrentDirectory), "run_disk");

            try
            {
                Directory.CreateDirectory(fatDir);
                Process.Start(new ProcessStartInfo { FileName = fatDir, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowWorkspaceFeedback(StatusKind.Warning, $"Could not open '{fatDir}': {ex.Message}");
            }
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            UefiPackage.RunFireAndForget(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                UefiPackage.Instance?.ShowOptionPage(typeof(UefiOptionsPage));
            }, "UefiDevKit/OpenSettings");
        }
    }
}
