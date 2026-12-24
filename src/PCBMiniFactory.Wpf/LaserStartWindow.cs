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
    /// Letzte Abfrage vor dem Start aus der App: Höhe, Lage und was vorher zu prüfen ist. Vorgabe ist Abbrechen, damit
    /// Enter nichts startet.
    /// </summary>
    public sealed class LaserStartWindow : Window
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

        /// <param name="note">Was für diesen Schritt auf dem Bett liegen muss, oder null.</param>
        /// <param name="dryRunPercent">Laserleistung beim Probelauf.</param>
        /// <param name="depth">Tiefster Fokus unter der Oberfläche in mm; 0, wenn der Fokus oben bleibt.</param>
        public LaserStartWindow(string fileName, LaserStartCheck check, double thickness, double correction, double depth, string duration, int dryRunPercent, string note = null)
        {
            Title = "Laser starten";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = fileName, FontWeight = FontWeights.Bold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(Text("Laufzeit " + duration, 2));
            if (note != null)
            {
                var hint = Text(note, 8);
                hint.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(hint);
            }

            panel.Children.Add(Text("Höhe: Fokus " + Mm(check.Focus) + " + Material " + Mm(thickness)
                + (correction == 0 ? "" : (correction > 0 ? " + " : " − ") + "Korrektur " + Mm(Math.Abs(correction)))
                + " = Maschinen-Z " + Mm(check.TargetZ) + " mm", 12));
            if (depth > 0) panel.Children.Add(Text("Der Fokus wandert je Durchgang tiefer, bis " + Mm(depth) + " mm unter die Oberfläche.", 2));
            panel.Children.Add(Text("Lage auf dem Bett: X " + Mm(check.Area.MinX) + " … " + Mm(check.Area.MaxX)
                + ", Y " + Mm(check.Area.MinY) + " … " + Mm(check.Area.MaxY) + " mm (Nullpunkt vom Touchscreen)", 2));
            if (check.OutsideBed)
            {
                var warning = Text("Achtung: Der Auftrag ragt über das Bett hinaus. Nullpunkt oder Lage prüfen.", 8);
                warning.Foreground = Brushes.Firebrick;
                warning.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(warning);
            }
            panel.Children.Add(Text("Der Kopf fährt zuerst von seiner jetzigen Stelle senkrecht auf diese Höhe. Danach startet der Auftrag "
                + "ohne weitere Rückfrage am Gerät. Vorher prüfen: Material liegt, Materialstärke stimmt, nichts steht im Weg, "
                + "Gehäuse zu, jemand ist dabei.", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var test = Button("Probelauf mit " + dryRunPercent + " %", "FlatButton",
                "Fährt alles ab wie im echten Auftrag, der Laser leuchtet mit " + dryRunPercent + " %. Einstellbar im Maschinenprofil unter Laser.");
            test.Click += (s, e) => { DryRun = true; DialogResult = true; };
            var start = Button("Laser starten", "PrimaryButton", "Fährt auf Fokushöhe, lädt hoch und startet.");
            start.IsEnabled = !check.OutsideBed;
            start.Click += (s, e) => DialogResult = true;
            var cancel = Button("Abbrechen", "FlatButton", null);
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

        /// <summary>Nur abfahren, mit der kleinen Leistung für den Probelauf.</summary>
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

        internal static string Mm(double value) => value.ToString("0.0#", De);
    }
}
