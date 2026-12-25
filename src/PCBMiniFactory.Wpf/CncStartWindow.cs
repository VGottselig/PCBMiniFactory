using PCBMiniFactory.Machine;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Last prompt before drilling and milling. What the tool was zeroed on has to be chosen every time: a wrong
    /// default would drill into the bed. The default is Cancel so that Enter starts nothing.
    /// </summary>
    public sealed class CncStartWindow : Window
    {
        /// <param name="job">Key figures of the job, Z measured from the bed.</param>
        /// <param name="unmeasured">The Z origin is still the same as for the previous tool.</param>
        public CncStartWindow(string fileName, string tool, CncStartCheck check, double thickness, GCodeStatistics job, string duration, bool unmeasured, string note = null)
        {
            Title = CncStarter.Caption;
            Width = 540;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = fileName, FontWeight = FontWeights.Bold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(LaserStartWindow.Text("Duration " + duration, 2));
            panel.Children.Add(Strong("Must be mounted: " + tool + (note == null ? "" : "\n" + note), 8));

            panel.Children.Add(LaserStartWindow.Text("Origin from the touchscreen: X " + LaserStartWindow.Mm(check.Origin.X) + ", Y " + LaserStartWindow.Mm(check.Origin.Y)
                + ", Z " + LaserStartWindow.Mm(check.Origin.Z) + " mm on the machine", 12));
            panel.Children.Add(LaserStartWindow.Text("Position on the bed: X " + LaserStartWindow.Mm(check.Area.MinX) + " … " + LaserStartWindow.Mm(check.Area.MaxX)
                + ", Y " + LaserStartWindow.Mm(check.Area.MinY) + " … " + LaserStartWindow.Mm(check.Area.MaxY) + " mm", 2));
            if (check.OutsideBed) panel.Children.Add(Warning("Warning: the job extends beyond the bed. Check origin or placement."));
            if (unmeasured)
                panel.Children.Add(Warning("Warning: the Z origin is exactly the same as for the previous tool. Set it again on the touchscreen after every change."));

            panel.Children.Add(Strong("What was the tip of this tool touching when Z was set?", 14));
            var surface = Choice("On top of the material", "Material " + LaserStartWindow.Mm(thickness) + " mm thick");
            var ground = Choice("On the bed", "next to the material");
            panel.Children.Add(surface);
            panel.Children.Add(ground);
            var depth = LaserStartWindow.Text("Please choose, then the job can be started.", 6);
            panel.Children.Add(depth);

            double below = -job.MinZ;
            panel.Children.Add(LaserStartWindow.Text("The tool moves from its current position straight up or down to " + LaserStartWindow.Mm(job.MaxZ - thickness)
                + " mm above the material, then sideways, later at the configured safe height. Clamps must not be in the way. The job starts without further confirmation on the device. "
                + "Check first: material fixed, enclosure closed, dust extraction on, someone is present.", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var test = LaserStartWindow.Button("Air run", "FlatButton", "Runs through everything, spindle off, at least " + LaserStartWindow.Mm(CncStart.AirClearance)
                + " mm above the material. Do not press “Pause” meanwhile: after “Resume” the Snapmaker switches the spindle on. Cancel with “Stop”.");
            test.Click += (s, e) => { AirRun = true; DialogResult = true; };
            var start = LaserStartWindow.Button(CncStarter.Caption, "PrimaryButton", "Uploads and starts with the spindle running.");
            start.Click += (s, e) => DialogResult = true;
            var cancel = LaserStartWindow.Button("Cancel", "FlatButton", null);
            cancel.IsCancel = true;
            cancel.IsDefault = true;
            test.IsEnabled = start.IsEnabled = false;
            foreach (var b in new[] { test, start, cancel }) buttons.Children.Add(b);
            panel.Children.Add(LaserStartWindow.Text("Air run: spindle off, everything raised. Do not press “Pause” meanwhile, otherwise the spindle starts on “Resume”; “Stop” is fine.", 8));
            panel.Children.Add(buttons);

            void Choose(SpindleZero zero)
            {
                Zero = zero;
                test.IsEnabled = start.IsEnabled = !check.OutsideBed;
                double deepest = job.MinZ - (zero == SpindleZero.Surface ? thickness : 0);
                depth.Text = "Lowest point: Z " + LaserStartWindow.Mm(deepest) + " mm from your origin, that is "
                    + (below > 0.0005 ? LaserStartWindow.Mm(below) + " mm below the underside of the material." : LaserStartWindow.Mm(thickness - job.MinZ) + " mm below the surface.");
            }
            surface.Checked += (s, e) => Choose(SpindleZero.Surface);
            ground.Checked += (s, e) => Choose(SpindleZero.Base);
            Content = panel;
            Loaded += (s, e) => cancel.Focus();
        }

        /// <summary>What the tool was zeroed on; null while nothing is chosen.</summary>
        public SpindleZero? Zero { get; private set; }

        /// <summary>Only run through it, spindle off and above the material.</summary>
        public bool AirRun { get; private set; }

        private static RadioButton Choice(string text, string detail) => new RadioButton
        {
            Content = text + "  (" + detail + ")",
            GroupName = "zero",
            Margin = new Thickness(0, 6, 0, 0),
        };

        private static TextBlock Strong(string text, double top)
        {
            var block = LaserStartWindow.Text(text, top);
            block.FontWeight = FontWeights.SemiBold;
            return block;
        }

        private static TextBlock Warning(string text)
        {
            var block = Strong(text, 8);
            block.Foreground = Brushes.Firebrick;
            return block;
        }
    }
}
