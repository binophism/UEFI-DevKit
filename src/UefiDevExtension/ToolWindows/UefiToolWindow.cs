using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;

namespace UefiDevExtension.ToolWindows
{
    [Guid("e491c14d-7204-4c55-8db6-43a9bf0df180")]
    public class UefiToolWindow : ToolWindowPane
    {
        private readonly UefiToolWindowControl _control;

        public UefiToolWindow() : base(null)
        {
            this.Caption = "UEFI Development Kit";
            _control = new UefiToolWindowControl();
            this.Content = _control;
        }

        public void ShowGuidGeneratorTab() => _control.SelectTab(UefiToolWindowControl.ToolTab.GuidLab);

        public void ShowExplorerTab() => _control.SelectTab(UefiToolWindowControl.ToolTab.Explorer);
    }
}
