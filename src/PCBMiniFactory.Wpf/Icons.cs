using PCBMiniFactory.Workflow;
using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Farbige Icons auf einem Raster von 24 × 24. Jedes zeigt, was am Werkstück passiert: Holz ist braun, die Platine grün,
    /// Kupfer orange, der Laserstrahl rot, das Werkzeug grau.
    /// Eigene Zeichnungen statt Schriftart oder Paket, damit sie auf Windows 10 und 11 gleich aussehen.
    /// </summary>
    public static class Icons
    {
        private const string Ink = "#4A5362", Steel = "#B4BECB", Paper = "#FFFFFF", Blue = "#2F7FEA", Sky = "#CFE3FC", Red = "#E5382B",
            Green = "#2E9E5F", DarkGreen = "#1E7A47", Copper = "#DD8A3E", Gold = "#F5C84B", Wood = "#DDB47C", DarkWood = "#A9763B", Burnt = "#5B3A1E", Grey = "#A3ACB9";

        // Laserkopf mit Strahl bis y = 16.
        private static readonly Part[] Beam = { Fill("M8,1.5 H16 V6 L13.5,8.5 H10.5 L8,6 Z", Ink), Line("M12,8.5 V16", Red, 2) };

        // ---------- Schritte der Platinen-App ----------

        /// <summary>Platine mit Leiterbahnen und Chip.</summary>
        public static ImageSource Board { get; } = Draw(
            Fill("M2,4 H22 V20 H2 Z", Green, DarkGreen, 1.2), Line("M6,8 H10 L13,11 H18 M6,12 H8 L11,15", Gold, 1.6),
            Dot(6, 8, 1.5, Gold), Dot(6, 12, 1.5, Gold), Dot(18, 8, 1.5, Gold), Line("M18,8 V11", Gold, 1.6), Fill("M11,13.5 H18.5 V18 H11 Z", "#22303A"));

        /// <summary>Zwei Passstifte stecken im Tisch.</summary>
        public static ImageSource Pins { get; } = Draw(
            Fill("M1.5,13 H22.5 V21 H1.5 Z", Steel, Ink, 1.2), Fill("M4.5,5 A2,2 0 0 1 8.5,5 V18 H4.5 Z", Blue, "#1B57AC", 1), Fill("M15.5,5 A2,2 0 0 1 19.5,5 V18 H15.5 Z", Blue, "#1B57AC", 1));

        /// <summary>Kupferrohling mit zwei Löchern.</summary>
        public static ImageSource Blank { get; } = Draw(
            Fill("M4,2 H20 V22 H4 Z", Copper, "#A8611F", 1.2), Dot(12, 6, 2.1, Paper, "#A8611F", 1.2), Dot(12, 18, 2.1, Paper, "#A8611F", 1.2));

        /// <summary>Laser trennt Kupfer auf der Platine.</summary>
        public static ImageSource CopperLaser { get; } = Draw(
            Fill("M1.5,17 H22.5 V22 H1.5 Z", Green), Line("M1.5,16.5 H9 M15,16.5 H22.5", Copper, 2.6, flat: true), Beam[0], Beam[1]);

        /// <summary>Grüner Lack liegt über dem Kupfer, die Pads sind frei.</summary>
        public static ImageSource Mask { get; } = Draw(
            Line("M2,16.5 L12,21.5 L22,16.5", Grey, 2.2), Line("M2,12.5 L12,17.5 L22,12.5", Copper, 2.2), Fill("M12,2.5 L22.5,8 L12,13.5 L1.5,8 Z", Green, DarkGreen, 1),
            Fill("M9,8 A2,1.2 0 1 0 5,8 A2,1.2 0 1 0 9,8 Z M19,8 A2,1.2 0 1 0 15,8 A2,1.2 0 1 0 19,8 Z", Gold));

        /// <summary>Weiße Schrift auf der Platine.</summary>
        public static ImageSource Silk { get; } = Draw(
            Fill("M2,4 H22 V20 H2 Z", Green, DarkGreen, 1.2), Line("M6,16 V8 H9 A2.2,2.2 0 0 1 9,12.4 H6 M9,12.4 L11.3,16 M14.5,9.8 L17,8 V16", Paper, 1.9));

        /// <summary>Spiralbohrer im Loch der Platine.</summary>
        public static ImageSource Drill { get; } = Draw(
            Fill("M1.5,15 H8.5 V20 H1.5 Z M15.5,15 H22.5 V20 H15.5 Z", Green, DarkGreen, 1), Fill("M9.5,7 H14.5 V19 L12,22.5 L9.5,19 Z", Steel, Ink, 1),
            Line("M9.8,12 L14.2,9 M9.8,16 L14.2,13 M9.8,20 L14.2,17", Ink, 1.2), Fill("M7,1.5 H17 V7 H7 Z", Ink));

        /// <summary>Folie mit Öffnungen, darin Lotpaste.</summary>
        public static ImageSource Stencil { get; } = Draw(
            Fill("M2,4 H22 V20 H2 Z", "#E3E8EE", Ink, 1.3), Fill("M5,7 H8 V11 H5 Z M10.5,7 H13.5 V11 H10.5 Z M16,7 H19 V11 H16 Z", "#69758A"),
            Fill("M5,14 H11 V17 H5 Z M13,14 H19 V17 H13 Z", "#69758A"));

        /// <summary>Platine, ringsum ausgeschnitten und an Stegen gehalten.</summary>
        public static ImageSource Outline { get; } = Draw(
            Fill("M6,6 H18 V18 H6 Z", Green, DarkGreen, 1), Line("M2.5,9 V2.5 H9 M15,2.5 H21.5 V9 M21.5,15 V21.5 H15 M9,21.5 H2.5 V15", Red, 2.2));

        // ---------- Schritte der SVG-App ----------

        /// <summary>Kurve mit Anfasspunkten: das Motiv.</summary>
        public static ImageSource Vector { get; } = Draw(
            Line("M4,19 L9,5 M20,5 L15,19", Grey, 1.2), Line("M4,19 C9,5 15,19 20,5", Blue, 2.6), Dot(9, 5, 1.6, Grey), Dot(15, 19, 1.6, Grey),
            Fill("M1.8,16.8 H6.2 V21.2 H1.8 Z M17.8,2.8 H22.2 V7.2 H17.8 Z", Paper, Ink, 1.5));

        /// <summary>Laser füllt eine Fläche Zeile für Zeile.</summary>
        public static ImageSource LaserFill { get; } = Draw(
            Fill("M2,12 H22 V22.5 H2 Z", Wood, DarkWood, 1), Line("M4.5,14.2 H19.5 M4.5,17 H19.5 M4.5,19.8 H12", Burnt, 1.8, flat: true), Beam[0], Line("M12,8.5 V19.8", Red, 2));

        /// <summary>Laser fährt eine Linie nach.</summary>
        public static ImageSource LaserLines { get; } = Draw(
            Fill("M2,12 H22 V22.5 H2 Z", Wood, DarkWood, 1), Line("M4,20 C6,14 9,14.5 12,17", Burnt, 2), Line("M12,17 C15,20 18,20 20,15", "#B98C50", 1.4), Beam[0], Line("M12,8.5 V17", Red, 2));

        /// <summary>Gravierstichel in einer V-Nut.</summary>
        public static ImageSource MillEngrave { get; } = Draw(
            Fill("M1.5,13 H8.5 L12,18.5 L15.5,13 H22.5 V22.5 H1.5 Z", Wood, DarkWood, 1), Fill("M8.5,6 H15.5 V11 L12,17 L8.5,11 Z", Steel, Ink, 1), Fill("M7,1.5 H17 V6 H7 Z", Ink));

        /// <summary>Flacher Fräser in einer Tasche.</summary>
        public static ImageSource MillPocket { get; } = Draw(
            Fill("M1.5,11 H5 V18.5 H19 V11 H22.5 V22.5 H1.5 Z", Wood, DarkWood, 1), Fill("M8.5,6 H15.5 V18 H8.5 Z", Steel, Ink, 1),
            Line("M9,11 L15,8 M9,14.5 L15,11.5 M9,18 L15,15", Ink, 1.2), Fill("M7,1.5 H17 V6 H7 Z", Ink));

        /// <summary>Teil aus Holz, ringsum ausgeschnitten und an Stegen gehalten.</summary>
        public static ImageSource CutOut { get; } = Draw(
            Dot(12, 12, 6, Wood, DarkWood, 1.2), Line("M12,2.5 A9.5,9.5 0 0 1 21.5,12 M20,17 A9.5,9.5 0 0 1 9,21 M4.5,18 A9.5,9.5 0 0 1 7,4", Red, 2.2));

        // ---------- Maschine ----------

        public static ImageSource Camera { get; } = Draw(
            Fill("M2,7.5 H7 L9,4 H15 L17,7.5 H22 V20 H2 Z", Ink), Dot(12, 13.5, 4.6, Paper), Dot(12, 13.5, 3.2, Blue), Dot(19.3, 10, 0.9, Gold));

        /// <summary>Lupe mit Plus.</summary>
        public static ImageSource Magnifier { get; } = Draw(
            Line("M15.5,15.5 L21,21", Ink, 3.4), Dot(10, 10, 7, Sky, Ink, 1.8), Line("M10,6.8 V13.2 M6.8,10 H13.2", Blue, 2));

        public static ImageSource Light { get; } = Draw(
            Fill("M9,16.5 C9,13.5 5.5,12.5 5.5,8.5 A6.5,6.5 0 1 1 18.5,8.5 C18.5,12.5 15,13.5 15,16.5 Z", "#FFD24A", "#C98F0A", 1.3), Line("M9.5,19.3 H14.5 M10.5,22 H13.5", Ink, 2));

        public static ImageSource Fan { get; } = Draw(
            Fill("M12,12 C8,8 9,2 14,2 C18,2 17,8 12,12 M12,12 C16,8 22,9 22,14 C22,18 16,17 12,12 M12,12 C16,16 15,22 10,22 C6,22 7,16 12,12 M12,12 C8,16 2,15 2,10 C2,6 8,7 12,12", "#5BA4F5", "#1B66C9", 1),
            Dot(12, 12, 2, Ink));

        /// <summary>Datei geht zur Maschine.</summary>
        public static ImageSource Send { get; } = Draw(
            Line("M3,15 V21 H21 V15", Ink, 2.2), Fill("M12,2 L18.5,9 H14.3 V16.5 H9.7 V9 H5.5 Z", Blue));

        public static ImageSource Start { get; } = Draw(Dot(12, 12, 10.5, Green), Fill("M9,6.5 L18,12 L9,17.5 Z", Paper));

        // ---------- Datei und Hilfe ----------

        /// <summary>Leeres Blatt mit Plus.</summary>
        public static ImageSource New { get; } = Draw(
            Fill("M4,2 H14 L19,7 V22 H4 Z", Paper, Ink, 1.5), Line("M14,2 V7 H19", Ink, 1.3), Dot(17, 17, 5.5, Green), Line("M17,14 V20 M14,17 H20", Paper, 1.8));

        /// <summary>Offener Ordner.</summary>
        public static ImageSource Open { get; } = Draw(
            Fill("M2,4 H9 L11,6.5 H20 V20 H2 Z", "#D99A1C"), Fill("M5.5,10 H23 L19.5,20.5 H2 Z", Gold, "#B97F10", 0.9));

        /// <summary>Geschlossener Ordner.</summary>
        public static ImageSource Folder { get; } = Draw(
            Fill("M2,4 H9 L11,6.5 H22 V20 H2 Z", "#D99A1C"), Fill("M2,9 H22 V20 H2 Z", Gold, "#B97F10", 0.9));

        /// <summary>Diskette.</summary>
        public static ImageSource Save { get; } = Draw(
            Fill("M3,3 H17.5 L21,6.5 V21 H3 Z", Blue, "#1B57AC", 1), Fill("M7.5,3.5 H15.5 V8.5 H7.5 Z", Sky), Fill("M12.7,4.3 H14.4 V7.6 H12.7 Z", "#1B57AC"), Fill("M6.5,12.5 H17.5 V20.5 H6.5 Z", Paper),
            Line("M8.7,15 H15.3 M8.7,17.8 H15.3", Grey, 1.2));

        /// <summary>Diskette für farbigen Grund.</summary>
        public static ImageSource SaveLight { get; } = Draw(
            Line("M3,3 H17.5 L21,6.5 V21 H3 Z", Paper, 1.9), Fill("M7.5,3.5 H15.5 V8.5 H7.5 Z M6.5,13 H17.5 V20.5 H6.5 Z", Paper));

        /// <summary>Karte mit Lesezeichen: gemerkte Werte.</summary>
        public static ImageSource Presets { get; } = Draw(
            Fill("M4,2 H20 V22 H4 Z", Paper, Ink, 1.5), Fill("M12.5,2 H17.5 V11 L15,8.7 L12.5,11 Z", Red), Line("M7,14 H17 M7,17.8 H14", Grey, 1.7), Line("M7,6 H9.5 M7,9.5 H9.5", Grey, 1.7));

        /// <summary>Testfelder, von hell nach dunkel gebrannt.</summary>
        public static ImageSource MaterialTest { get; } = Draw(
            Fill("M1.5,1.5 H22.5 V22.5 H1.5 Z", "#F0D9B5", DarkWood, 1), Fill("M4,4 H8.5 V8.5 H4 Z", "#DDB47C"), Fill("M9.75,4 H14.25 V8.5 H9.75 Z M4,9.75 H8.5 V14.25 H4 Z", "#C08F52"),
            Fill("M15.5,4 H20 V8.5 H15.5 Z M9.75,9.75 H14.25 V14.25 H9.75 Z M4,15.5 H8.5 V20 H4 Z", "#94612C"), Fill("M15.5,9.75 H20 V14.25 H15.5 Z M9.75,15.5 H14.25 V20 H9.75 Z", "#643D19"), Fill("M15.5,15.5 H20 V20 H15.5 Z", "#2E1A0A"));

        /// <summary>Zahnrad.</summary>
        public static ImageSource Settings { get; } = Draw(Fill(Gear(8, 10.8, 8), "#6B7789"), Dot(12, 12, 3.6, Paper));

        public static ImageSource Info { get; } = Draw(Dot(12, 12, 10.5, Blue), Line("M12,11 V17.5", Paper, 2.6), Dot(12, 6.8, 1.6, Paper));

        public static ImageSource Check { get; } = Draw(Dot(12, 12, 10.5, Green), Line("M7,12.5 L10.7,16 L17,8.5", Paper, 2.6));

        public static ImageSource Warning { get; } = Draw(Fill("M12,2.5 L22.5,21 H1.5 Z", Red, Red, 1.5), Line("M12,9 V14.5", Paper, 2.4), Dot(12, 18, 1.4, Paper));

        public static ImageSource For(StepKind kind) => kind switch
        {
            StepKind.TableHoles => Pins,
            StepKind.BlankHoles => Blank,
            StepKind.Copper => CopperLaser,
            StepKind.SolderMask => Mask,
            StepKind.Silk => Silk,
            StepKind.Drill => Drill,
            StepKind.PasteStencil => Stencil,
            StepKind.Outline => Outline,
            _ => Board,
        };

        // ---------- Zeichnen ----------

        private sealed record Part(Geometry Shape, Brush Fill, Pen Pen);

        private static Part Fill(string data, string fill, string stroke = null, double width = 0) => Shape(Geometry.Parse(data), fill, stroke, width);

        private static Part Dot(double x, double y, double radius, string fill, string stroke = null, double width = 0) =>
            Shape(new EllipseGeometry(new Point(x, y), radius, radius), fill, stroke, width);

        /// <param name="flat">Gerade Enden statt runder.</param>
        private static Part Line(string data, string stroke, double width, bool flat = false)
        {
            var cap = flat ? PenLineCap.Flat : PenLineCap.Round;
            return new Part(Geometry.Parse(data), null, new Pen(Color(stroke), width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round });
        }

        private static Part Shape(Geometry shape, string fill, string stroke, double width) =>
            new Part(shape, Color(fill), stroke == null ? null : new Pen(Color(stroke), width) { LineJoin = PenLineJoin.Round });

        private static Brush Color(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        private static string Gear(int teeth, double outer, double inner)
        {
            var data = new StringBuilder();
            double step = 2 * Math.PI / teeth;
            for (int i = 0; i < teeth; i++)
                foreach (var (angle, radius) in new[] { (-0.32, inner), (-0.2, outer), (0.2, outer), (0.32, inner) })
                    data.Append(data.Length == 0 ? "M" : " L").Append(string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}",
                        12 + radius * Math.Cos((i + angle) * step), 12 + radius * Math.Sin((i + angle) * step)));
            return data.Append(" Z").ToString();
        }

        private static ImageSource Draw(params Part[] parts)
        {
            var group = new DrawingGroup();
            // Unsichtbarer Rahmen, damit alle Icons gleich groß erscheinen.
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
            foreach (var part in parts) group.Children.Add(new GeometryDrawing(part.Fill, part.Pen, part.Shape));
            group.ClipGeometry = new RectangleGeometry(new Rect(0, 0, 24, 24));
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
