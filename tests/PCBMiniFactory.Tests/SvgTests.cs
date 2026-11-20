using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using PCBMiniFactory.Workflow;
using System;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>
    /// SVG lasern und fräsen. Die Testdatei ist 60 × 40 mm groß und hat drei Farben: ein schwarzes Rechteck 20 × 10 mm
    /// (gefüllt), einen roten Kreis mit Radius 8 mm (nur Linie) und eine blaue offene Linie von 20 mm.
    /// </summary>
    public class SvgTests
    {
        private const string Black = "#000000", Red = "#FF0000", Blue = "#0000FF";

        private static VectorDrawing Drawing() => SvgImporter.Load(TestData.Fixture("colors.svg"));

        private static VectorDrawing Placed(Action<SvgSettings> change = null) => SvgPlanner.Place(Drawing(), Settings(change).Placement);

        private static SvgSettings Settings(Action<SvgSettings> change = null)
        {
            var s = new SvgSettings();
            change?.Invoke(s);
            return s;
        }

        private static double Area(System.Collections.Generic.IEnumerable<Polygon> polygons) =>
            polygons.Sum(p => PolygonOperations.SignedArea(p));

        [Fact]
        public void Load_ReadsFillsAndLinesWithColorsInMillimetres()
        {
            var drawing = Drawing();

            Assert.Equal(new[] { Black, Blue, Red }, drawing.Colors);
            // Y nach oben: Die Linie bei y = 30 von oben liegt 10 mm über dem unteren Rand.
            Assert.Equal(5, drawing.Bounds.MinX, 2);
            Assert.Equal(53, drawing.Bounds.MaxX, 1);
            Assert.Equal(10, drawing.Bounds.MinY, 2);
            Assert.Equal(35, drawing.Bounds.MaxY, 2);
            Assert.Equal(200, Area(SvgPlanner.Fills(drawing, SvgSettings.AllColors)), 1);
        }

        [Fact]
        public void Fills_OnlyTheChosenColor_ClosedLinesCountAsAreasForCutting()
        {
            var drawing = Drawing();

            Assert.Empty(SvgPlanner.Fills(drawing, Red));
            Assert.Equal(Math.PI * 64, Area(SvgPlanner.Areas(drawing, Red)), 0);
            Assert.Empty(SvgPlanner.Areas(drawing, Blue));
        }

        [Fact]
        public void Place_PutsTheChosenReferenceOnTheOffset()
        {
            var bottomLeft = Placed(s => { s.Placement.OffsetX = 10; s.Placement.OffsetY = 20; });
            var center = Placed(s => { s.Placement.Origin = SvgOrigin.Center; s.Placement.Scale = 50; });

            Assert.Equal(10, bottomLeft.Bounds.MinX, 6);
            Assert.Equal(20, bottomLeft.Bounds.MinY, 6);
            Assert.Equal(0, center.Bounds.Center.X, 6);
            Assert.Equal(0, center.Bounds.Center.Y, 6);
            Assert.Equal(24, center.Bounds.MaxX - center.Bounds.MinX, 1);
        }

        [Fact]
        public void LaserLines_OnTheLine_FollowsEveryLineAndAreaEdge()
        {
            var output = SvgPlanner.Plan(Placed(), Settings(s => s.LaserLines.Passes = 2), SvgOperation.LaserLines);

            Assert.Equal(Tool.Laser, output.Tool);
            Assert.Equal(6, output.Paths.Count);
            // Rechteck 60 mm, Kreis rund 50,3 mm, Linie 20 mm; zwei Durchgänge.
            Assert.Equal(2 * (60 + 2 * Math.PI * 8 + 20), output.PathLength, 0);
        }

        [Fact]
        public void LaserFill_HatchesOnlyTheFilledAreaAndUsesPower()
        {
            var output = SvgPlanner.Plan(Placed(), Settings(s => { s.LaserFill.LineWidth = 0.5; s.LaserFill.Power = 50; }), SvgOperation.LaserFill);
            var lines = output.BuildGCode(MachineProfile.Default).Lines;

            Assert.True(output.Paths.SelectMany(p => p.Points).All(p => p.X >= -1e-6 && p.X <= 20 + 1e-6 && p.Y >= 15 - 1e-6 && p.Y <= 25 + 1e-6));
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
        }

        [Fact]
        public void MillCut_Outside_KeepsThePartSizeAndLeavesTabs()
        {
            var output = SvgPlanner.Plan(Placed(), Settings(s => { s.MillCut.Color = Red; s.MillCut.ToolDiameter = 2; s.MillCut.TabCount = 3; }), SvgOperation.MillCut);

            Assert.Equal(Tool.Spindle, output.Tool);
            var circle = Assert.Single(output.Paths);
            var center = Bounds2D.Of(circle.Points).Center;
            Assert.All(circle.Points, p => Assert.InRange(Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y)), 8.99, 9.01));
            Assert.Equal(3, output.Tabs.Count);
        }

        [Fact]
        public void MillCut_OpenLinesAreCutOnTheLine()
        {
            var output = SvgPlanner.Plan(Placed(), Settings(s => { s.MillCut.Color = Blue; s.MillCut.TabCount = 0; }), SvgOperation.MillCut);

            var line = Assert.Single(output.Paths);
            Assert.Equal(20, output.PathLength, 3);
            Assert.Equal(line.Points[0].Y, line.Points[^1].Y, 6);
        }

        [Fact]
        public void MillPocket_ClearsLayerByLayerDownToTheDepth()
        {
            var settings = Settings(s =>
            {
                s.Placement.MaterialHeight = 3;
                s.MillPocket.ToolDiameter = 2;
                s.MillPocket.Depth = 1;
                s.MillPocket.DepthPerPass = 0.5;
            });
            var output = SvgPlanner.Plan(Placed(), settings, SvgOperation.MillPocket);
            var cutting = output.Simulate(MachineProfile.Default).Where(m => m.SpindleOn && !m.Rapid && m.From != m.To).ToList();

            Assert.True(output.Paths.Count > 1);
            Assert.Equal(new[] { 2.5, 2.0 }, cutting.Select(m => Math.Round(m.Z, 3)).Distinct());
            // Erst die ganze obere Lage, dann die untere.
            int firstDeep = cutting.FindIndex(m => m.Z < 2.25);
            Assert.True(cutting.Skip(firstDeep).All(m => m.Z < 2.25));
        }

        [Fact]
        public void MillEngrave_StaysAtTheEngravingDepth()
        {
            var settings = Settings(s => { s.Placement.MaterialHeight = 3; s.MillEngrave.Depth = 0.3; s.MillEngrave.DepthPerPass = 0.3; });
            var moves = SvgPlanner.Plan(Placed(), settings, SvgOperation.MillEngrave).Simulate(MachineProfile.Default);

            Assert.Equal(2.7, moves.Where(m => m.SpindleOn && m.From != m.To).Min(m => m.Z), 6);
        }

        [Fact]
        public void Settings_RoundTripKeepsEverything()
        {
            var settings = Settings(s =>
            {
                s.Placement.Origin = SvgOrigin.Center;
                s.MillCut.Side = CutSide.Inside;
                s.LaserLines.Color = Red;
                s.Enabled[SvgOperation.MillCut] = true;
                s.Enabled[SvgOperation.LaserFill] = false;
            });

            var copy = SvgSettings.FromJson(settings.ToJson());

            Assert.Equal(SvgOrigin.Center, copy.Placement.Origin);
            Assert.Equal(CutSide.Inside, copy.MillCut.Side);
            Assert.Equal(Red, copy.LaserLines.Color);
            Assert.True(copy.IsEnabled(SvgOperation.MillCut));
            Assert.False(copy.IsEnabled(SvgOperation.LaserFill));
            Assert.True(new SvgSettings().IsEnabled(SvgOperation.LaserFill));
        }
    }
}
