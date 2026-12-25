using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Last prompt before starting from the app: height, position and what to check first. The default is Cancel so that
    /// Enter starts nothing.
    /// </summary>
    public sealed class LaserStartWindow : Window
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <param name="note">What has to be on the bed for this step, or null.</param>
        /// <param name="dryRunPercent">Laser power during the dry run.</param>
        /// <param name="depth">How much deeper the head goes at most during the job, in mm.</param>
        public LaserStartWindow(string fileName, LaserStartCheck check, double thickness, double correction, double depth, string duration, int dryRunPercent, string note = null)
        {
            Title = "Start laser";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = fileName, FontWeight = FontWeights.Bold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(Text("Duration " + duration, 2));
            if (note != null)
            {
                var hint = Text(note, 8);
                hint.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(hint);
            }

            panel.Children.Add(Text("Height: focus " + Mm(check.Focus) + " + material " + Mm(thickness)
                + (correction == 0 ? "" : (correction > 0 ? " + " : " − ") + "correction " + Mm(Math.Abs(correction)))
                + " = machine Z " + Mm(check.TargetZ) + " mm", 12));
            if (depth > 0) panel.Children.Add(Text("During the job the head goes up to " + Mm(depth) + " mm lower.", 2));
            panel.Children.Add(Text("Position on the bed: X " + Mm(check.Area.MinX) + " … " + Mm(check.Area.MaxX)
                + ", Y " + Mm(check.Area.MinY) + " … " + Mm(check.Area.MaxY) + " mm (origin from the touchscreen)", 2));
            if (check.OutsideBed)
            {
                var warning = Text("Warning: the job extends beyond the bed. Check origin or placement.", 8);
                warning.Foreground = Brushes.Firebrick;
                warning.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(warning);
            }
            panel.Children.Add(Text("The head first moves from its current position straight to this height. Then the job starts "
                + "without further confirmation on the device. Check first: material in place, material thickness correct, nothing in the way, "
                + "enclosure closed, someone is present.", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var test = Button("Dry run at " + dryRunPercent + " %", "FlatButton",
                "Runs through everything as in the real job, the laser glows at " + dryRunPercent + " %. Adjustable in the machine profile under Laser.");
            test.Click += (s, e) => { DryRun = true; DialogResult = true; };
            var start = Button("Start laser", "PrimaryButton", "Moves to focus height, uploads and starts.");
            start.IsEnabled = !check.OutsideBed;
            start.Click += (s, e) => DialogResult = true;
            var cancel = Button("Cancel", "FlatButton", null);
            cancel.IsCancel = true;
            cancel.IsDefault = true;
            buttons.Children.Add(test);
            buttons.Children.Add(start);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            test.IsEnabled = !check.OutsideBed;
            Content = panel;
            Loaded += (s, e) => cancel.Focus();
        }

        /// <summary>Only run through it, with the low power for the dry run.</summary>
        public bool DryRun { get; private set; }

        internal static TextBlock Text(string text, double top) =>
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };

        internal static Button Button(string text, string style, string tip) => new Button
        {
            Content = text,
            Style = (Style)Application.Current.Resources[style],
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = tip,
        };

        internal static string Mm(double value) => value.ToString("0.0#", Inv);
    }
}
