using PCBMiniFactory.Machine;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Prompt before the calibration grid with adjustable laser values. The default is Cancel so that Enter starts nothing.
    /// </summary>
    public sealed class CalibrationWindow : Window
    {
        /// <param name="settings">Edited directly.</param>
        /// <param name="duration">Duration for the current values as text.</param>
        public CalibrationWindow(CrossGridSettings settings, int crosses, Func<string> duration)
        {
            Title = "Calibrate camera";
            Width = 480;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(Text("The laser cuts " + crosses + " small crosses into paper, then the head moves up and takes a photo.", 0));
            var form = new PropertyForm(settings) { Margin = new Thickness(0, 14, 0, 0) };
            panel.Children.Add(form);
            var summary = Text("", 2);
            summary.FontWeight = FontWeights.SemiBold;
            panel.Children.Add(summary);
            panel.Children.Add(Text("Check first:\n• Two A4 sheets placed crosswise, equal margins left and right, edges fixed flat\n"
                + "• Nothing sticks up more than 10 mm above the bed\n• Enclosure closed, someone is present the whole time", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var start = Button("Start laser", "PrimaryButton");
            start.Click += (s, e) =>
            {
                // The click takes the focus from the field and applies its value; only then is the check valid.
                if (settings.Problem() == null) DialogResult = true;
            };
            var cancel = Button("Cancel", "FlatButton");
            cancel.IsCancel = true;
            cancel.IsDefault = true;
            buttons.Children.Add(start);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            Content = panel;

            void Update()
            {
                string problem = settings.Problem();
                start.IsEnabled = problem == null;
                summary.Text = problem ?? "In effect: " + settings.Power + " %, " + settings.Feed + " mm/min, duration about " + duration();
                summary.Foreground = problem == null ? (Brush)Application.Current.Resources["TextBrush"] : Brushes.Firebrick;
            }
            form.Changed += (s, e) => Update();
            Update();
            Loaded += (s, e) => cancel.Focus();
        }

        private static TextBlock Text(string text, double top) =>
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };

        private static Button Button(string text, string style) => new Button
        {
            Content = text,
            Style = (Style)Application.Current.Resources[style],
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(8, 0, 0, 0),
        };
    }
}