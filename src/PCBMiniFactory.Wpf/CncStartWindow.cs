using PCBMiniFactory.Machine;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Letzte Abfrage vor dem Bohren und Fräsen. Worauf eingemessen wurde, muss jedes Mal gewählt werden: Eine falsche
    /// Vorgabe würde ins Bett bohren. Vorgabe ist Abbrechen, damit Enter nichts startet.
    /// </summary>
    public sealed class CncStartWindow : Window
    {
        /// <param name="job">Kennzahlen des Auftrags, Z ab der Unterlage.</param>
        /// <param name="unmeasured">Der Z-Nullpunkt steht noch wie beim vorigen Werkzeug.</param>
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
            panel.Children.Add(LaserStartWindow.Text("Laufzeit " + duration, 2));
            panel.Children.Add(Strong("Montiert sein muss: " + tool + (note == null ? "" : "\n" + note), 8));

            panel.Children.Add(LaserStartWindow.Text("Nullpunkt vom Touchscreen: X " + LaserStartWindow.Mm(check.Origin.X) + ", Y " + LaserStartWindow.Mm(check.Origin.Y)
                + ", Z " + LaserStartWindow.Mm(check.Origin.Z) + " mm auf der Maschine", 12));
            panel.Children.Add(LaserStartWindow.Text("Lage auf dem Bett: X " + LaserStartWindow.Mm(check.Area.MinX) + " … " + LaserStartWindow.Mm(check.Area.MaxX)
                + ", Y " + LaserStartWindow.Mm(check.Area.MinY) + " … " + LaserStartWindow.Mm(check.Area.MaxY) + " mm", 2));
            if (check.OutsideBed) panel.Children.Add(Warning("Achtung: Der Auftrag ragt über das Bett hinaus. Nullpunkt oder Lage prüfen."));
            if (unmeasured)
                panel.Children.Add(Warning("Achtung: Der Z-Nullpunkt steht genau wie beim vorigen Werkzeug. Nach jedem Wechsel am Touchscreen neu einmessen."));

            panel.Children.Add(Strong("Worauf stand die Spitze dieses Werkzeugs beim Einmessen von Z?", 14));
            var surface = Choice("Oben auf dem Material", "Material " + LaserStartWindow.Mm(thickness) + " mm stark");
            var ground = Choice("Auf der Unterlage", "neben dem Material");
            panel.Children.Add(surface);
            panel.Children.Add(ground);
            var depth = LaserStartWindow.Text("Bitte wählen, dann lässt sich starten.", 6);
            panel.Children.Add(depth);

            double below = -job.MinZ;
            panel.Children.Add(LaserStartWindow.Text("Das Werkzeug fährt von seiner jetzigen Stelle senkrecht auf " + LaserStartWindow.Mm(job.MaxZ - thickness)
                + " mm über dem Material, dann seitlich los, später im eingestellten Sicherheitsabstand. Klemmen dürfen nicht im Weg stehen. Der Auftrag startet ohne weitere Rückfrage am Gerät. "
                + "Vorher prüfen: Material fest, Gehäuse zu, Staubabsaugung an, jemand ist dabei.", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var test = LaserStartWindow.Button("Luftlauf", "FlatButton", "Fährt alles ab, Spindel aus, mindestens " + LaserStartWindow.Mm(CncStart.AirClearance)
                + " mm über dem Material. Dabei nicht „Pause“ drücken: Nach „Weiter“ schaltet der Snapmaker die Spindel ein. Abbrechen geht mit „Stopp“.");
            test.Click += (s, e) => { AirRun = true; DialogResult = true; };
            var start = LaserStartWindow.Button(CncStarter.Caption, "PrimaryButton", "Lädt hoch und startet mit laufender Spindel.");
            start.Click += (s, e) => DialogResult = true;
            var cancel = LaserStartWindow.Button("Abbrechen", "FlatButton", null);
            cancel.IsCancel = true;
            cancel.IsDefault = true;
            test.IsEnabled = start.IsEnabled = false;
            foreach (var b in new[] { test, start, cancel }) buttons.Children.Add(b);
            panel.Children.Add(LaserStartWindow.Text("Luftlauf: Spindel aus, alles höher. Dabei nicht „Pause“ drücken, sonst läuft die Spindel bei „Weiter“ an; „Stopp“ geht.", 8));
            panel.Children.Add(buttons);

            void Choose(SpindleZero zero)
            {
                Zero = zero;
                test.IsEnabled = start.IsEnabled = !check.OutsideBed;
                double deepest = job.MinZ - (zero == SpindleZero.Surface ? thickness : 0);
                depth.Text = "Tiefster Punkt: Z " + LaserStartWindow.Mm(deepest) + " mm ab deinem Nullpunkt, das ist "
                    + (below > 0.0005 ? LaserStartWindow.Mm(below) + " mm unter der Unterseite des Materials." : LaserStartWindow.Mm(thickness - job.MinZ) + " mm unter der Oberfläche.");
            }
            surface.Checked += (s, e) => Choose(SpindleZero.Surface);
            ground.Checked += (s, e) => Choose(SpindleZero.Base);
            Content = panel;
            Loaded += (s, e) => cancel.Focus();
        }

        /// <summary>Worauf eingemessen wurde; null, solange nichts gewählt ist.</summary>
        public SpindleZero? Zero { get; private set; }

        /// <summary>Nur abfahren, Spindel aus und über dem Material.</summary>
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
