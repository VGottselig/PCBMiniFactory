using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>
    /// Prüft GerberTools an kleinen Dateien, deren Geometrie von Hand nachgerechnet ist: Blenden, Makros, Flächen,
    /// Polarität, Bohrdateien und die Erkennung der Lagen. Hält fest, worauf wir uns bei der Bibliothek verlassen.
    /// </summary>
    public class GerberGeometryTests
    {
        private const string Head = "%FSLAX46Y46*%\n%MOMM*%\n%LPD*%\n";

        /// <summary>Lädt Dateien (Name, Inhalt) als eine Platine.</summary>
        private static BoardData Load(params (string Name, string Text)[] files)
        {
            using var temp = new TestData.TempDirectory();
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(temp.Path, name), text);
            return GerberBoard.LoadBoardData(temp.Path);
        }

        private static IReadOnlyList<Polygon> Copper(string body) =>
            Load(("board.gtl", Head + body + "M02*\n")).Layer(LayerKind.Copper, BoardSide.Top);

        private static double Area(IEnumerable<Polygon> polygons) => Math.Abs(polygons.Sum(PolygonOperations.SignedArea));

        private static void AssertBounds(IEnumerable<Polygon> polygons, double minX, double minY, double maxX, double maxY, double tolerance = 0.01)
        {
            var b = Bounds2D.Of(polygons.SelectMany(p => p.Points));
            Assert.Equal(minX, b.MinX, tolerance);
            Assert.Equal(minY, b.MinY, tolerance);
            Assert.Equal(maxX, b.MaxX, tolerance);
            Assert.Equal(maxY, b.MaxY, tolerance);
        }

        // ---------- Blenden und Makros ----------

        [Theory]
        [InlineData("C,2", Math.PI, 2, 2)]
        [InlineData("R,4X2", 8, 4, 2)]
        [InlineData("O,4X2", 4 + Math.PI, 4, 2)]
        public void Aperture_HasItsSizeAndArea(string aperture, double area, double width, double height)
        {
            var copper = Copper("%ADD10" + aperture + "*%\nD10*\nX10000000Y20000000D03*\n");

            // Kreise kommen als 20-Eck an, dem fehlen 1,6 % der Fläche.
            Assert.Equal(area, Area(copper), 0.06);
            AssertBounds(copper, 10 - width / 2, 20 - height / 2, 10 + width / 2, 20 + height / 2);
        }

        [Fact]
        public void Macro_CenterLineWithParameters_IsRotated()
        {
            var copper = Copper("%AMREC*21,1,$1,$2,0,0,$3*%\n%ADD10REC,4X2X90*%\nD10*\nX10000000Y10000000D03*\n");

            Assert.Equal(8, Area(copper), 0.01);
            AssertBounds(copper, 9, 8, 11, 12);
        }

        [Fact]
        public void Macro_Outline_KeepsItsCorners()
        {
            // Rechtwinkliges Dreieck mit den Schenkeln 3 und 4.
            var copper = Copper("%AMTRI*4,1,3,0,0,3,0,0,4,0,0,0*%\n%ADD10TRI*%\nD10*\nX1000000Y1000000D03*\n");

            Assert.Equal(6, Area(copper), 0.01);
            AssertBounds(copper, 1, 1, 4, 5);
        }

        [Fact]
        public void Macro_RoundedRectangle_LikeKiCad()
        {
            // 4 × 2 mm, Eckradius 0,5: Mittelteil, zwei Querbalken und vier Kreise.
            const string macro = "%AMRR*21,1,4,1,0,0,0*21,1,3,2,0,0,0*1,1,1,1.5,0.5*1,1,1,-1.5,0.5*1,1,1,-1.5,-0.5*1,1,1,1.5,-0.5*%\n";
            var copper = Copper(macro + "%ADD10RR*%\nD10*\nX10000000Y10000000D03*\n");

            Assert.Equal(8 - (4 - Math.PI) * 0.25, Area(copper), 0.03);
            AssertBounds(copper, 8, 9, 12, 11);
        }

        // ---------- Linien, Flächen, Polarität ----------

        [Fact]
        public void Line_IsAsWideAsItsAperture()
        {
            var copper = Copper("%ADD10C,0.5*%\nD10*\nX0Y0D02*\nX10000000Y0D01*\n");

            Assert.Equal(10 * 0.5 + Math.PI * 0.0625, Area(copper), 0.02);
            AssertBounds(copper, -0.25, -0.25, 10.25, 0.25);
        }

        [Fact]
        public void Region_IsFilled()
        {
            var copper = Copper("G36*\nX0Y0D02*\nG01*\nX10000000Y0D01*\nX10000000Y5000000D01*\nX0Y5000000D01*\nX0Y0D01*\nG37*\n");

            Assert.Equal(50, Area(copper), 0.01);
            AssertBounds(copper, 0, 0, 10, 5);
        }

        [Fact]
        public void Region_WithArc_FollowsTheCircle()
        {
            // Halbkreis mit Radius 5 über der X-Achse, gegen den Uhrzeigersinn von (10, 0) nach (0, 0).
            var copper = Copper("G75*\nG36*\nX0Y0D02*\nG01*\nX10000000Y0D01*\nG03*\nX0Y0I-5000000J0D01*\nG01*\nG37*\n");

            Assert.Equal(Math.PI * 25 / 2, Area(copper), 0.3);
            AssertBounds(copper, 0, 0, 10, 5, 0.03);
        }

        [Fact]
        public void ClearPolarity_CutsOutOfTheCopperBelow_AndLaterCopperStays()
        {
            const string big = "G36*\nX0Y0D02*\nG01*\nX10000000Y0D01*\nX10000000Y10000000D01*\nX0Y10000000D01*\nX0Y0D01*\nG37*\n";
            const string window = "%LPC*%\nG36*\nX3000000Y3000000D02*\nG01*\nX7000000Y3000000D01*\nX7000000Y7000000D01*\nX3000000Y7000000D01*\nX3000000Y3000000D01*\nG37*\n";
            const string island = "%LPD*%\n%ADD10R,2X2*%\nD10*\nX5000000Y5000000D03*\n";

            Assert.Equal(100 - 16, Area(Copper(big + window)), 0.01);
            Assert.Equal(100 - 16 + 4, Area(Copper(big + window + island)), 0.01);
        }

        [Fact]
        public void ClearPolarity_AppliesToLines()
        {
            // Isolationslinie von 1 mm quer durch eine Fläche von 10 × 10 mm.
            var copper = Copper("%ADD10R,10X10*%\n%ADD11C,1*%\nD10*\nX5000000Y5000000D03*\n%LPC*%\nD11*\nX-1000000Y5000000D02*\nX11000000Y5000000D01*\n");

            Assert.Equal(90, Area(copper), 0.05);
            Assert.Equal(2, copper.Count);
        }

        [Fact]
        public void Inches_AreConverted()
        {
            var board = Load(("board.gtl", "%FSLAX24Y24*%\n%MOIN*%\n%LPD*%\n%ADD10R,0.1X0.05*%\nD10*\nX10000Y5000D03*\nM02*\n"));

            AssertBounds(board.Layer(LayerKind.Copper, BoardSide.Top), 25.4 - 1.27, 12.7 - 0.635, 25.4 + 1.27, 12.7 + 0.635);
        }

        // ---------- Bohrdateien ----------

        /// <summary>Kupfer unter allen Bohrungen: GerberTools verwirft Bohrdateien, die keine andere Lage berühren.</summary>
        private const string Plate = Head + "%ADD10R,100X100*%\nD10*\nX0Y0D03*\nM02*\n";

        private static IReadOnlyList<Drill> Drills(string text) =>
            Load(("board.gtl", Plate), ("board.drl", text)).Drills;

        private static void AssertDrills(IReadOnlyList<Drill> actual, params (double X, double Y, double Diameter)[] expected)
        {
            Assert.Equal(expected.Length, actual.Count);
            foreach (var e in expected)
                Assert.Contains(actual, d => Math.Abs(d.Center.X - e.X) < 0.01 && Math.Abs(d.Center.Y - e.Y) < 0.01 && Math.Abs(d.Diameter - e.Diameter) < 0.002);
        }

        [Fact]
        public void Excellon_MetricDecimal_KeepsPositionsAndDiameters()
        {
            AssertDrills(Drills("M48\nMETRIC\nT1C0.300\nT2C1.000\n%\nG90\nG05\nT1\nX5.0Y6.5\nX-2.25Y3.0\nT2\nX10.0Y20.0\nT0\nM30\n"),
                (5, 6.5, 0.3), (-2.25, 3, 0.3), (10, 20, 1.0));
        }

        [Fact]
        public void Excellon_InchDecimal_LikeKiCad()
        {
            AssertDrills(Drills("M48\nFMAT,2\nINCH\nT1C0.0394\n%\nG90\nG05\nT1\nX1.0Y-0.5\nT0\nM30\n"), (25.4, -12.7, 1.001));
        }

        [Fact]
        public void Excellon_MetricTrailingZeros_WithoutDecimalPoint()
        {
            // TZ: Nullen am Ende stehen da, führende fehlen. 000.000 heißt drei Stellen nach dem Komma.
            AssertDrills(Drills("M48\nMETRIC,TZ,000.000\nT1C0.800\n%\nG90\nG05\nT1\nX5000Y12500\nT0\nM30\n"), (5, 12.5, 0.8));
        }

        [Fact]
        public void Excellon_MetricLeadingZeros_WithoutDecimalPoint()
        {
            // LZ: Nullen am Anfang stehen da, am Ende fehlen sie. 005 heißt 5 mm, 0125 heißt 12,5 mm.
            AssertDrills(Drills("M48\nMETRIC,LZ,000.000\nT1C0.800\n%\nG90\nG05\nT1\nX005Y0125\nT0\nM30\n"), (5, 12.5, 0.8));
        }

        [Fact]
        public void Excellon_Slot_IsDrilledInTheMiddle_WithTheToolDiameter()
        {
            AssertDrills(Drills("M48\nMETRIC\nT1C1.000\n%\nG90\nG05\nT1\nX5.0Y5.0G85X8.0Y5.0\nX20.0Y5.0\nT0\nM30\n"),
                (6.5, 5, 1.0), (20, 5, 1.0));
        }

        [Fact]
        public void Excellon_SeveralFiles_AreCombined()
        {
            const string one = "M48\nMETRIC\nT1C0.600\n%\nG90\nG05\nT1\nX1.0Y1.0\nT0\nM30\n";
            var board = Load(("board.gtl", Plate),
                ("board-PTH.drl", one), ("board-NPTH.drl", one.Replace("X1.0Y1.0", "X9.0Y9.0").Replace("0.600", "3.200")));

            AssertDrills(board.Drills, (1, 1, 0.6), (9, 9, 3.2));
        }

        // ---------- Erkennung der Lagen ----------

        [Theory]
        // KiCad mit Protel-Endungen, EasyEDA, KiCad mit .gbr.
        [InlineData("b-F_Cu.gtl", LayerKind.Copper, BoardSide.Top)]
        [InlineData("b-B_Cu.gbl", LayerKind.Copper, BoardSide.Bottom)]
        [InlineData("b-F_Mask.gts", LayerKind.SolderMask, BoardSide.Top)]
        [InlineData("b-B_Mask.gbs", LayerKind.SolderMask, BoardSide.Bottom)]
        [InlineData("b-F_Silkscreen.gto", LayerKind.Silk, BoardSide.Top)]
        [InlineData("b-B_Silkscreen.gbo", LayerKind.Silk, BoardSide.Bottom)]
        [InlineData("b-F_Paste.gtp", LayerKind.Paste, BoardSide.Top)]
        [InlineData("b-B_Paste.gbp", LayerKind.Paste, BoardSide.Bottom)]
        [InlineData("Gerber_TopSolderMaskLayer.GTS", LayerKind.SolderMask, BoardSide.Top)]
        [InlineData("b-F_Cu.gbr", LayerKind.Copper, BoardSide.Top)]
        [InlineData("b-B_Cu.gbr", LayerKind.Copper, BoardSide.Bottom)]
        [InlineData("b-F_Mask.gbr", LayerKind.SolderMask, BoardSide.Top)]
        public void Layer_IsRecognizedByItsFileName(string file, LayerKind kind, BoardSide side)
        {
            var board = Load((file, Head + "%ADD10R,4X2*%\nD10*\nX10000000Y10000000D03*\nM02*\n"));

            Assert.True(board.HasLayer(kind, side));
            Assert.Equal(8, Area(board.Layer(kind, side)), 0.01);
        }

        [Theory]
        [InlineData("b.gko")]
        [InlineData("b-Edge_Cuts.gm1")]
        [InlineData("b-Edge_Cuts.gbr")]
        public void Outline_IsRecognized_WithItsCutout(string file)
        {
            const string frame = "%ADD10C,0.1*%\nD10*\nX0Y0D02*\nG01*\nX20000000Y0D01*\nX20000000Y15000000D01*\nX0Y15000000D01*\nX0Y0D01*\n"
                + "X5000000Y5000000D02*\nX10000000Y5000000D01*\nX10000000Y10000000D01*\nX5000000Y10000000D01*\nX5000000Y5000000D01*\n";

            var board = Load(("b.gtl", Head + "%ADD10C,1*%\nD10*\nX1000000Y1000000D03*\nM02*\n"), (file, Head + frame + "M02*\n"));

            Assert.True(board.HasOutline);
            AssertBounds(board.Outline, 0, 0, 20, 15, 0.1);
            Assert.Equal(300 - 25, Area(board.Outline), 4.0);
        }
    }
}
