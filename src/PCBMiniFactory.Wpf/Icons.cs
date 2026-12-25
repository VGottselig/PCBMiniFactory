using PCBMiniFactory.Workflow;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Einfarbige Linien-Icons auf einem Raster von 24 × 24: eine Strichstärke, runde Enden und Ecken. Farbe tragen nur der gewählte
    /// Schritt (<see cref="Selected"/>) und die Meldungen (Hinweis, Warnung, Haken).
    /// Eigene Zeichnungen statt Schriftart oder Paket, damit sie auf Windows 10 und 11 gleich aussehen.
    /// </summary>
    public static class Icons
    {
        private const string Ink = "#344054", White = "#FFFFFF", Blue = "#2F7FEA", Green = "#2B9A66", Red = "#D92D20";
        private const double Stroke = 1.7;

        private static readonly Dictionary<ImageSource, ImageSource> Highlighted = new Dictionary<ImageSource, ImageSource>();

        // ---------- Schritte der Platinen-App ----------

        /// <summary>Platine mit einer Leiterbahn.</summary>
        public static ImageSource Board { get; } = Draw(Box(3.5, 4.5, 17, 15, 2.5) + Circle(7.5, 9.5, 1.5) + "M9,9.5 H11.5 L14.5,14.5 H15" + Circle(16.5, 14.5, 1.5));

        /// <summary>Zwei Passstifte stecken im Tisch.</summary>
        public static ImageSource Pins { get; } = Draw(Box(3, 15, 18, 5.5, 1.5) + "M6,15 V6.5 a1.5,1.5 0 0 1 3,0 V15 M15,15 V6.5 a1.5,1.5 0 0 1 3,0 V15");

        /// <summary>Rohling mit zwei Löchern.</summary>
        public static ImageSource Blank { get; } = Draw(Box(5, 3, 14, 18, 2.5) + Circle(12, 7.3, 1.7) + Circle(12, 16.7, 1.7));

        /// <summary>Leiterbahnen mit Lötaugen.</summary>
        public static ImageSource Copper { get; } = Draw(Circle(5.5, 6, 2.2) + Circle(5.5, 18, 2.2) + Circle(18.5, 18, 2.2) + "M7.7,6 H11 L17.2,16.2 M7.7,18 H11");

        /// <summary>Ein Tropfen Lack.</summary>
        public static ImageSource Mask { get; } = Draw("M12,3 c3.8,4.3 6.5,7.5 6.5,11 a6.5,6.5 0 0 1 -13,0 c0,-3.5 2.7,-6.7 6.5,-11 z M9,14.5 a3,3 0 0 0 3,3");

        /// <summary>Schrift.</summary>
        public static ImageSource Silk { get; } = Draw("M5,7.5 V5 H19 V7.5 M12,5 V19.5 M9,19.5 H15");

        /// <summary>Spiralbohrer.</summary>
        public static ImageSource Drill { get; } = Draw(Box(8, 3, 8, 4.5, 1) + "M9.5,7.5 V16 L12,20.5 L14.5,16 V7.5 M9.5,12.2 L14.5,9.7 M9.5,16 L14.5,13.5");

        /// <summary>Folie mit Öffnungen.</summary>
        public static ImageSource Stencil { get; } = Draw(Box(3.5, 4.5, 17, 15, 2.5) + "M8,9 H10 M14,9 H16 M8,12 H10 M14,12 H16 M8,15 H10 M14,15 H16");

        /// <summary>Teil, ringsum ausgeschnitten und an Stegen gehalten.</summary>
        public static ImageSource Outline { get; } = Draw(Box(8, 8, 8, 8, 2)
            + "M3.5,9 V6 A2.5,2.5 0 0 1 6,3.5 H9 M15,3.5 H18 A2.5,2.5 0 0 1 20.5,6 V9 M20.5,15 V18 A2.5,2.5 0 0 1 18,20.5 H15 M9,20.5 H6 A2.5,2.5 0 0 1 3.5,18 V15");

        // ---------- Schritte der SVG-App ----------

        /// <summary>Kurve mit Anfasspunkten: das Motiv.</summary>
        public static ImageSource Vector { get; } = Draw(Box(3, 16.5, 4.5, 4.5, 1) + Box(16.5, 3, 4.5, 4.5, 1) + "M7.5,18.7 C16,18.7 8,5.3 16.5,5.3");

        /// <summary>Laserkopf über dem Material.</summary>
        public static ImageSource Laser { get; } = Draw("M8,3 H16 V7.5 L13.5,10.5 H10.5 L8,7.5 Z M12,13 V17.5 M8,15 L9.3,16.3 M16,15 L14.7,16.3 M3.5,20.5 H20.5");

        /// <summary>Gravierstichel in einer V-Nut.</summary>
        public static ImageSource MillEngrave { get; } = Draw("M9,3 H15 V9.5 L12,15.5 L9,9.5 Z M9,6.5 H15 M3,16 H8 L12,20.5 L16,16 H21");

        /// <summary>Flacher Fräser in einer Tasche.</summary>
        public static ImageSource MillPocket { get; } = Draw(Box(8.5, 3, 7, 12.5, 0.8) + "M8.5,8.5 L15.5,6 M8.5,12.5 L15.5,10 M3,12 V19 a1.5,1.5 0 0 0 1.5,1.5 H19.5 a1.5,1.5 0 0 0 1.5,-1.5 V12");

        // ---------- Maschine ----------

        public static ImageSource Camera { get; } = Draw("M5,7.5 H7.5 L9,5 H15 L16.5,7.5 H19 a2,2 0 0 1 2,2 V17 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V9.5 a2,2 0 0 1 2,-2 z" + Circle(12, 13, 3.3));

        /// <summary>Lupe mit Plus.</summary>
        public static ImageSource Magnifier { get; } = Draw(Circle(10.5, 10.5, 6.5) + "M15.3,15.3 L20.5,20.5 M10.5,8 V13 M8,10.5 H13");

        public static ImageSource Light { get; } = Draw("M9,17 c0,-2.5 -3,-3.5 -3,-7.5 a6,6 0 0 1 12,0 c0,4 -3,5 -3,7.5 z M10,20.5 H14");

        /// <summary>Luftzug.</summary>
        public static ImageSource Fan { get; } = Draw("M3,9 H13.5 A2.75,2.75 0 1 0 10.75,6.2 M3,13 H18 a2.75,2.75 0 1 1 -2.75,2.8 M3,17 H10");

        /// <summary>Datei geht zur Maschine.</summary>
        public static ImageSource Send { get; } = Draw("M21,3 L3,10 L10.5,13.5 L14,21 Z M21,3 L10.5,13.5");

        public static ImageSource Start { get; } = Draw("M8,5.2 c0,-0.8 0.9,-1.3 1.6,-0.9 l10,6.8 c0.6,0.4 0.6,1.4 0,1.8 l-10,6.8 c-0.7,0.4 -1.6,-0.1 -1.6,-0.9 z");

        // ---------- Datei und Hilfe ----------

        /// <summary>Leeres Blatt mit Plus.</summary>
        public static ImageSource New { get; } = Draw("M7,3 H14 L19,8 V19 a2,2 0 0 1 -2,2 H7 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 z M14,3 V8 H19 M12,11.5 V17.5 M9,14.5 H15");

        public static ImageSource Folder { get; } = Draw("M3,7 a2,2 0 0 1 2,-2 H8.6 a2,2 0 0 1 1.5,0.7 L11.5,7.3 H19 a2,2 0 0 1 2,2 V17 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 z");

        private const string Tray = "M4,15 V18 a2,2 0 0 0 2,2 H18 a2,2 0 0 0 2,-2 V15 M12,3.5 V15 M7.5,10.5 L12,15 L16.5,10.5";

        /// <summary>Pfeil in die Ablage.</summary>
        public static ImageSource Save { get; } = Draw(Tray);

        /// <summary>Speichern für farbigen Grund.</summary>
        public static ImageSource SaveLight { get; } = Draw(Tray, color: White);

        /// <summary>Gestapelte Platten.</summary>
        public static ImageSource Materials { get; } = Draw("M12,3 L21,7.5 L12,12 L3,7.5 Z M3,12 L12,16.5 L21,12 M3,16.5 L12,21 L21,16.5");

        /// <summary>Testfelder, eines davon getroffen.</summary>
        public static ImageSource MaterialTest { get; } = Draw(Box(3.5, 3.5, 7, 7, 1.5) + Box(13.5, 3.5, 7, 7, 1.5) + Box(3.5, 13.5, 7, 7, 1.5), solid: Box(13.5, 13.5, 7, 7, 1.5));

        /// <summary>Schieberegler.</summary>
        public static ImageSource Settings { get; } = Draw("M3.5,7 H13 M18,7 H20.5 M3.5,17 H6 M11,17 H20.5" + Circle(15.5, 7, 2.5) + Circle(8.5, 17, 2.5));

        public static ImageSource Info { get; } = Draw(Circle(12, 12, 9) + "M12,11 V16.5 M12,7.6 V7.7", color: Blue);

        public static ImageSource Check { get; } = Draw(Circle(12, 12, 9) + "M8,12.3 L11,15.2 L16,9.3", color: Green);

        public static ImageSource Warning { get; } = Draw("M10.3,4.2 L2.8,17.2 a2,2 0 0 0 1.7,3 H19.5 a2,2 0 0 0 1.7,-3 L13.7,4.2 a2,2 0 0 0 -3.4,0 z M12,9 V13.5 M12,16.8 V16.9", color: Red);

        public static ImageSource For(StepKind kind) => kind switch
        {
            StepKind.TableHoles => Pins,
            StepKind.BlankHoles => Blank,
            StepKind.Copper => Copper,
            StepKind.SolderMask => Mask,
            StepKind.Silk => Silk,
            StepKind.Drill => Drill,
            StepKind.PasteStencil => Stencil,
            StepKind.Outline => Outline,
            _ => Board,
        };

        /// <summary>Dasselbe Icon in Blau, für den gewählten Schritt.</summary>
        public static ImageSource Selected(ImageSource icon) => Highlighted[icon];

        // ---------- Zeichnen ----------

        private static string Circle(double x, double y, double r) => System.FormattableString.Invariant($"M{x - r},{y} a{r},{r} 0 1 0 {2 * r},0 a{r},{r} 0 1 0 {-2 * r},0 z ");

        /// <summary>Rechteck mit runden Ecken.</summary>
        private static string Box(double x, double y, double w, double h, double r) => System.FormattableString.Invariant(
            $"M{x + r},{y} h{w - 2 * r} a{r},{r} 0 0 1 {r},{r} v{h - 2 * r} a{r},{r} 0 0 1 {-r},{r} h{2 * r - w} a{r},{r} 0 0 1 {-r},{-r} v{2 * r - h} a{r},{r} 0 0 1 {r},{-r} z ");

        /// <param name="lines">Was als Linie gezogen wird.</param>
        /// <param name="solid">Was zusätzlich gefüllt wird.</param>
        private static ImageSource Draw(string lines, string solid = null, string color = Ink)
        {
            var icon = Render(lines, solid, color);
            Highlighted[icon] = color == Ink ? Render(lines, solid, Blue) : icon;
            return icon;
        }

        private static ImageSource Render(string lines, string solid, string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            var pen = new Pen(brush, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 24, 24)) };
            // Unsichtbarer Rahmen, damit alle Icons gleich groß erscheinen.
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
            group.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(lines)));
            if (solid != null) group.Children.Add(new GeometryDrawing(brush, pen, Geometry.Parse(solid)));
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
