using System;
using System.Windows;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Tells the user to allow the connection on the touchscreen of the device. Stays open until that has happened;
    /// the caller closes it. Not modal.
    /// </summary>
    public sealed class ConfirmOnDeviceWindow : Window
    {
        private bool _done;

        private ConfirmOnDeviceWindow(Window owner, string device, Action cancel)
        {
            Title = "Confirm on the " + device;
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = 420;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            var button = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            button.Click += (s, e) => Close();
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "Please tap “Allow” on the touchscreen of the " + device + ".", FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock
            {
                Text = "The printer is asking whether this app may connect. This is only needed once; the app remembers the permission.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
            });
            panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 6, Margin = new Thickness(0, 16, 0, 0) });
            panel.Children.Add(button);
            Content = panel;
            Closed += (s, e) => { if (!_done) cancel(); };
        }

        /// <param name="cancel">The user has cancelled or closed the window.</param>
        public static ConfirmOnDeviceWindow Open(Window owner, string device, Action cancel)
        {
            var window = new ConfirmOnDeviceWindow(owner, device, cancel);
            window.Show();
            return window;
        }

        /// <summary>Closes the window without cancelling.</summary>
        public void Done()
        {
            if (_done) return;
            _done = true;
            Close();
        }
    }
}
