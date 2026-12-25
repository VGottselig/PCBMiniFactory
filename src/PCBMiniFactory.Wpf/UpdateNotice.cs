using PCBMiniFactory.Machine;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Button in the status bar that only appears when there is a newer version. A click opens its download page in the browser.</summary>
    public sealed class UpdateNotice : Button
    {
        private string _version;

        public UpdateNotice()
        {
            Visibility = Visibility.Collapsed;
            SetResourceReference(StyleProperty, "FlatButton");
            Padding = new Thickness(10, 2, 10, 2);
            Click += (s, e) => Open();
        }

        /// <summary>Looks for a newer version in the background and shows or hides the notice.</summary>
        public async Task RefreshAsync()
        {
            string version = await Task.Run(() => new UpdateCheck(MachineLibrary.DefaultRoot).FindNewerAsync(AppVersion.Text, DateTime.UtcNow));
            _version = version;
            Visibility = version == null ? Visibility.Collapsed : Visibility.Visible;
            if (version == null) return;
            Content = "Version " + version + " available";
            AutomationProperties.SetName(this, (string)Content);
            ToolTip = "You are using " + AppVersion.Text + ". A click opens the download page in the browser. The check can be switched off under Settings.";
        }

        private void Open()
        {
            if (_version == null) return;
            string page = UpdateCheck.PageOf(_version);
            try
            {
                using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(this), "The browser could not be opened. The new version is here:\n" + page, "Update", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
