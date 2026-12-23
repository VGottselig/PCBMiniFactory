using PCBMiniFactory.Machine;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Abfrage vor dem Kalibriergitter mit einstellbaren Laserwerten. Vorgabe ist Abbrechen, damit Enter nichts startet.
    /// </summary>
    public sealed class CalibrationWindow : Window
    {
        /// <param name="settings">Wird direkt bearbeitet.</param>
        /// <param name="duration">Laufzeit für die gerade eingestellten Werte als Text.</param>
        public CalibrationWindow(CrossGridSettings settings, int crosses, Func<string> duration)
        {
            Title = "Kamera kalibrieren";
            Width = 480;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(Text("Der Laser schneidet " + crosses + " kleine Kreuze in Papier, danach fährt der Kopf hoch und macht ein Foto.", 0));
            var form = new PropertyForm(settings) { Margin = new Thickness(0, 14, 0, 0) };
            panel.Children.Add(form);
            var summary = Text("", 2);
            summary.FontWeight = FontWeights.SemiBold;
            panel.Children.Add(summary);
            panel.Children.Add(Text("Vorher prüfen:\n• Zwei A4-Blätter quer aufgelegt, links und rechts gleich viel Rand, Ränder flach befestigt\n"
                + "• Nichts ragt mehr als 10 mm über die Auflage\n• Gehäuse zu, jemand ist die ganze Zeit dabei", 12));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var start = Button("Laser starten", "PrimaryButton");
            start.Click += (s, e) =>
            {
                // Der Klick nimmt dem Feld den Fokus und übernimmt seinen Wert; erst danach gilt die Prüfung.
                if (settings.Problem() == null) DialogResult = true;
            };
            var cancel = Button("Abbrechen", "FlatButton");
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
                summary.Text = problem ?? "Es gilt: " + settings.Power + " %, " + settings.Feed + " mm/min, Dauer etwa " + duration();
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