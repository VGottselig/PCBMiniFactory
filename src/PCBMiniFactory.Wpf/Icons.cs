using PCBMiniFactory.Workflow;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Linien-Icons auf einem Raster von 24 × 24, gezeichnet mit Kontur und ohne Füllung.
    /// Eigene Geometrien statt Schriftart oder Paket, damit sie auf Windows 10 und 11 gleich aussehen.
    /// </summary>
    public static class Icons
    {
        /// <summary>Laserkopf mit Strahl auf der Oberfläche.</summary>
        public static Geometry Laser { get; } = Make("M8,3 H16 V8 H8 Z M12,8 V15 M9,18 L12,15 L15,18 M4,21 H20");

        /// <summary>Gestapelte Lagen.</summary>
        public static Geometry Mask { get; } = Make("M3,8 L12,4 L21,8 L12,12 Z M3,12 L12,16 L21,12 M3,16 L12,20 L21,16");

        /// <summary>Buchstabe A.</summary>
        public static Geometry Silk { get; } = Make("M5,20 L12,4 L19,20 M8,14 H16");

        /// <summary>Bohrfutter, Schaft und Spitze.</summary>
        public static Geometry Drill { get; } = Make("M8,2 H16 V6 H8 Z M12,6 V9 M10,9 H14 V17 L12,21 L10,17 Z M10,12 L14,14");

        /// <summary>Folie mit Öffnungen.</summary>
        public static Geometry Stencil { get; } = Make("M3,5 H21 V19 H3 Z M7,9 H10 M7,13 H10 M14,9 H17 M14,13 H17 M7,16 H17");

        /// <summary>Kontur mit Lücken: ausgeschnitten, an Stegen gehalten.</summary>
        public static Geometry Outline { get; } = Make("M4,4 H10 M14,4 H20 V10 M20,14 V20 H14 M10,20 H4 V14 M4,10 V4");

        /// <summary>Zwei Stifte auf einer Achse.</summary>
        public static Geometry Pins { get; } = Make("M12,2 V22 M9,6 A3,3 0 1 0 15,6 A3,3 0 1 0 9,6 M9,18 A3,3 0 1 0 15,18 A3,3 0 1 0 9,18");

        /// <summary>Rohling mit zwei Löchern.</summary>
        public static Geometry Blank { get; } = Make("M5,3 H19 V21 H5 Z M10.5,6.5 A1.5,1.5 0 1 0 13.5,6.5 A1.5,1.5 0 1 0 10.5,6.5 M10.5,17.5 A1.5,1.5 0 1 0 13.5,17.5 A1.5,1.5 0 1 0 10.5,17.5");

        /// <summary>Platine mit Leiterbahnen.</summary>
        public static Geometry Board { get; } = Make("M3,5 H21 V19 H3 Z M7,9 H11 V13 H15 M15,15 H17 M7,15 H9");

        /// <summary>Kurve mit Anfasspunkten: eine Vektorgrafik.</summary>
        public static Geometry Vector { get; } = Make("M4,19 C7,5 17,19 20,5 M2,19 H6 M18,5 H22");

        /// <summary>Fläche mit Schraffur.</summary>
        public static Geometry Hatch { get; } = Make("M4,4 H20 V20 H4 Z M4,12 L12,4 M4,20 L20,4 M12,20 L20,12");

        /// <summary>Fräser über einer Mulde.</summary>
        public static Geometry Pocket { get; } = Make("M10,2 H14 V10 L12,13 L10,10 Z M3,15 H7 V20 H17 V15 H21");

        public static Geometry Info { get; } = Make("M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 M12,11 V16 M12,7.5 V8");

        /// <summary>Wenden links-rechts.</summary>
        public static Geometry Flip { get; } = Make("M12,3 V21 M9,7 L4,12 L9,17 Z M15,7 L20,12 L15,17 Z");

        /// <summary>Werkzeugwechsel.</summary>
        public static Geometry Swap { get; } = Make("M4,8 H18 M14,4 L18,8 L14,12 M20,16 H6 M10,12 L6,16 L10,20");

        public static Geometry Open { get; } = Make("M3,6 H9 L11,8 H21 V19 H3 Z");

        public static Geometry Settings { get; } = Make("M4,6 H13 M17,6 H20 M15,4 V8 M4,12 H7 M11,12 H20 M9,10 V14 M4,18 H13 M17,18 H20 M15,16 V20");

        public static Geometry Save { get; } = Make("M12,3 V15 M7,10 L12,15 L17,10 M4,20 H20");

        public static Geometry Check { get; } = Make("M5,12 L10,17 L19,7");

        public static Geometry Warning { get; } = Make("M12,3 L22,20 H2 Z M12,9 V14 M12,17 V17.5");

        public static Geometry Folder { get; } = Make("M3,6 H9 L11,8 H21 V19 H3 Z M3,10 H21");

        public static Geometry For(StepKind kind) => kind switch
        {
            StepKind.TableHoles => Pins,
            StepKind.BlankHoles => Blank,
            StepKind.Copper => Laser,
            StepKind.SolderMask => Mask,
            StepKind.Silk => Silk,
            StepKind.Drill => Drill,
            StepKind.PasteStencil => Stencil,
            StepKind.Outline => Outline,
            _ => Board,
        };

        private static Geometry Make(string data)
        {
            var geometry = Geometry.Parse(data);
            geometry.Freeze();
            return geometry;
        }
    }
}
