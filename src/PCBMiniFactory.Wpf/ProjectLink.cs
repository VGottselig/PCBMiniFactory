using PCBMiniFactory.Machine;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Link in the status bar to the project page on GitHub: user guide, downloads, reporting problems.</summary>
    public sealed class ProjectLink : Button
    {
        public ProjectLink()
        {
            SetResourceReference(StyleProperty, "ToolButton");
            Padding = new Thickness(8, 2, 8, 2);
            var text = new TextBlock { Text = "GitHub", TextDecorations = TextDecorations.Underline };
            text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            Content = text;
            AutomationProperties.SetName(this, "Project page on GitHub");
            ToolTip = "Opens the project page in the browser: user guide, downloads, reporting problems";
            Click += (s, e) => OpenInBrowser(this, UpdateCheck.ProjectUrl);
        }

        /// <summary>Opens a page in the browser; if that fails, the address is shown.</summary>
        internal static void OpenInBrowser(DependencyObject source, string page)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(source), "The browser could not be opened. The page is here:\n" + page, "GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
