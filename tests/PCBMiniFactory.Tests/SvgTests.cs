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

        /// <summary>Plant einen Schritt mit geänderten Einstellungen.</summary>
        private static StepOutput Plan<T>(SvgOperation operation, Action<T> change, Action<SvgSettings> settings = null) where T : class, ISvgStepSettings
        {
            var s = Settings(settings);
            var step = SvgStep.Create(operation);
            change?.Invoke((T)step.Settings);
            return SvgPlanner.Plan(SvgPlanner.Place(Drawing(), s.Placement), step, s);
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
            var output = Plan<SvgLaserLineSettings>(SvgOperation.LaserLines, s => s.Passes = 2);

            Assert.Equal(Tool.Laser, output.Tool);
            Assert.Equal(6, output.Paths.Count);
            // Rechteck 60 mm, Kreis rund 50,3 mm, Linie 20 mm; zwei Durchgänge.
            Assert.Equal(2 * (60 + 2 * Math.PI * 8 + 20), output.PathLength, 0);
        }

        [Fact]
        public void LaserFill_HatchesOnlyTheFilledAreaAndUsesPower()
        {
            var output = Plan<SvgLaserFillSettings>(SvgOperation.LaserFill, s => { s.LineWidth = 0.5; s.Power = 50; });
            var lines = output.BuildGCode(MachineProfile.Default).Lines;

            Assert.True(output.Paths.SelectMany(p => p.Points).All(p => p.X >= -1e-6 && p.X <= 20 + 1e-6 && p.Y >= 15 - 1e-6 && p.Y <= 25 + 1e-6));
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
        }

        [Fact]
        public void MillCut_Outside_KeepsThePartSizeAndLeavesTabs()
        {
            var output = Plan<SvgCutSettings>(SvgOperation.MillCut, s => { s.Color = Red; s.ToolDiameter = 2; s.TabCount = 3; });

            Assert.Equal(Tool.Spindle, output.Tool);
            var circle = Assert.Single(output.Paths);
            var center = Bounds2D.Of(circle.Points).Center;
            Assert.All(circle.Points, p => Assert.InRange(Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y)), 8.99, 9.01));
            Assert.Equal(3, output.Tabs.Count);
        }

        [Fact]
        public void MillCut_OpenLinesAreCutOnTheLine()
        {
            var output = Plan<SvgCutSettings>(SvgOperation.MillCut, s => { s.Color = Blue; s.TabCount = 0; });

            var line = Assert.Single(output.Paths);
            Assert.Equal(20, output.PathLength, 3);
            Assert.Equal(line.Points[0].Y, line.Points[^1].Y, 6);
        }

        [Fact]
        public void MillPocket_ClearsLayerByLayerDownToTheDepth()
        {
            var output = Plan<SvgPocketSettings>(SvgOperation.MillPocket, s =>
            {
                s.ToolDiameter = 2;
                s.Depth = 1;
                s.DepthPerPass = 0.5;
            }, s => s.Placement.MaterialHeight = 3);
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
            var moves = Plan<SvgEngraveSettings>(SvgOperation.MillEngrave, s => { s.Depth = 0.3; s.DepthPerPass = 0.3; }, s => s.Placement.MaterialHeight = 3)
                .Simulate(MachineProfile.Default);

            Assert.Equal(2.7, moves.Where(m => m.SpindleOn && m.From != m.To).Min(m => m.Z), 6);
        }

        [Fact]
        public void Settings_RoundTripKeepsStepsOrderAndPresets()
        {
            var settings = Settings(s =>
            {
                s.Placement.Origin = SvgOrigin.Center;
                s.Steps.Clear();
                var cut = SvgStep.Create(SvgOperation.MillCut);
                ((SvgCutSettings)cut.Settings).Side = CutSide.Inside;
                var red = SvgStep.Create(SvgOperation.LaserLines, enabled: false);
                red.Settings.Color = Red;
                red.Settings.Preset = "Schneiden";
                s.Steps.Add(cut);
                s.Steps.Add(red);
                s.Presets.Add(new SvgPreset { Name = "Pappe", Tool = SvgPresetTool.Laser, Feed = 900, Power = 35 });
            });

            var copy = SvgSettings.FromJson(settings.ToJson());

            Assert.Equal(SvgOrigin.Center, copy.Placement.Origin);
            Assert.Equal(new[] { SvgOperation.MillCut, SvgOperation.LaserLines }, copy.Steps.Select(s => s.Operation));
            Assert.Equal(CutSide.Inside, ((SvgCutSettings)copy.Steps[0].Settings).Side);
            Assert.Null(copy.Steps[0].LaserFill);
            Assert.False(copy.Steps[1].Enabled);
            Assert.Equal(Red, copy.Steps[1].Settings.Color);
            Assert.Equal("Schneiden", copy.Steps[1].Settings.Preset);
            Assert.Equal(35, copy.FindPreset("Pappe", SvgPresetTool.Laser).Power);
        }

        [Fact]
        public void Settings_OldFormBecomesOneStepPerOperation_ValuesKept()
        {
            const string old = @"{ ""Placement"": { ""MaterialHeight"": 4 },
                ""LaserFill"": { ""Color"": ""#000000"", ""Feed"": 1234, ""Power"": 42 },
                ""MillCut"": { ""TabCount"": 2 },
                ""Enabled"": { ""LaserFill"": false, ""MillCut"": true } }";

            var s = SvgSettings.FromJson(old);

            Assert.Equal(Enum.GetValues(typeof(SvgOperation)).Cast<SvgOperation>(), s.Steps.Select(x => x.Operation));
            var fill = (SvgLaserFillSettings)s.Steps[0].Settings;
            Assert.Equal((Black, 1234, 42.0, SvgPreset.Custom), (fill.Color, fill.Feed, fill.Power, fill.Preset));
            Assert.False(s.Steps[0].Enabled);
            Assert.True(s.Steps.Single(x => x.Operation == SvgOperation.MillCut).Enabled);
            Assert.Equal(2, ((SvgCutSettings)s.Steps.Single(x => x.Operation == SvgOperation.MillCut).Settings).TabCount);
            Assert.Equal(4, s.Placement.MaterialHeight);
            Assert.NotEmpty(s.Presets);
            // Die alte Form wird nicht wieder geschrieben.
            Assert.DoesNotContain("\"Enabled\": {", s.ToJson());
            Assert.True(new SvgSettings().Steps.Single(x => x.Operation == SvgOperation.LaserFill).Enabled);
        }

        [Fact]
        public void Preset_SuppliesFeedAndPower_AndDetachKeepsTheValues()
        {
            var settings = Settings(s => s.Presets.Add(new SvgPreset { Name = "Halb", Tool = SvgPresetTool.Laser, Feed = 777, Power = 50 }));
            var step = SvgStep.Create(SvgOperation.LaserFill);
            step.Settings.Preset = "Halb";
            settings.Steps = new System.Collections.Generic.List<SvgStep> { step };

            var lines = SvgPlanner.Plan(SvgPlanner.Place(Drawing(), settings.Placement), step, settings).BuildGCode(MachineProfile.Default).Lines;
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
            Assert.Contains(lines, l => l.Contains("F777"));

            settings.RenamePreset(SvgPresetTool.Laser, "Halb", "Hälfte");
            Assert.Equal("Hälfte", step.Settings.Preset);

            settings.DetachPreset(settings.Presets[^1], SvgPresetTool.Laser, "Hälfte");
            var own = (SvgLaserFillSettings)step.Settings;
            Assert.Equal((SvgPreset.Custom, 777, 50.0), (own.Preset, own.Feed, own.Power));
        }

        [Fact]
        public void Preset_Missing_IsAnError()
        {
            var ex = Assert.ThrowsAny<Exception>(() => Plan<SvgLaserFillSettings>(SvgOperation.LaserFill, s => s.Preset = "Gibt es nicht"));
            Assert.Contains("Gibt es nicht", ex.Message);
        }

        [Fact]
        public void LaserLines_SeveralPasses_LowerTheFocusEachPass()
        {
            var profile = MachineProfile.Default with { LaserFocusHeight = 20 };
            var output = Plan<SvgLaserLineSettings>(SvgOperation.LaserLines, s => { s.Color = Blue; s.Passes = 3; s.Thickness = 3; }, s => s.Placement.MaterialHeight = 3);

            var heights = output.Simulate(profile).Where(m => m.LaserOn && m.From != m.To).Select(m => Math.Round(m.Z, 3)).Distinct();

            Assert.Equal(new[] { 23.0, 22.0, 21.0 }, heights);
            Assert.Equal(3 * 20, output.PathLength, 3);
        }

        private static Polyline Square(double from, double to) => new Polyline(new[]
        {
            new Point2D(from, from), new Point2D(to, from), new Point2D(to, to), new Point2D(from, to), new Point2D(from, from),
        });

        [Fact]
        public void InnerFirstPasses_InnermostFirst_EachPathFinishedBeforeTheNext()
        {
            var outer = Square(0, 30);
            var hole = Square(5, 25);
            var island = Square(10, 20);
            var lineInPart = new Polyline(new[] { new Point2D(2, 2), new Point2D(4, 2) });
            var outside = new Polyline(new[] { new Point2D(40, 0), new Point2D(50, 0) });

            var passes = SvgPlanner.InnerFirstPasses(new[] { outer, outside, hole, lineInPart, island }, 2, 2, 3);

            Assert.All(passes, p => Assert.Single(p.Paths));
            Assert.Equal(new[] { island, island, hole, hole, lineInPart, lineInPart, outer, outer, outside, outside }, passes.Select(p => p.Paths[0]));
            Assert.Equal(Enumerable.Repeat(new[] { 3.0, 2.0 }, 5).SelectMany(h => h), passes.Select(p => p.MaterialHeight));
        }

        [Fact]
        public void LaserLines_ThicknessAboveMaterial_IsAnError()
        {
            Assert.ThrowsAny<ArgumentException>(() =>
                Plan<SvgLaserLineSettings>(SvgOperation.LaserLines, s => { s.Passes = 2; s.Thickness = 5; }, s => s.Placement.MaterialHeight = 3));
        }

        [Fact]
        public void SeveralSteps_OneProgram_StartOnceEndOnce_EachWithItsPower()
        {
            var s = Settings();
            var placed = SvgPlanner.Place(Drawing(), s.Placement);
            var fill = SvgStep.Create(SvgOperation.LaserFill);
            ((SvgLaserFillSettings)fill.Settings).Power = 50;
            var cut = SvgStep.Create(SvgOperation.LaserLines);
            cut.Settings.Color = Red;
            ((SvgLaserLineSettings)cut.Settings).Power = 100;
            var profile = MachineProfile.Default;

            var file = StepOutput.BuildGCode(new[] { SvgPlanner.Plan(placed, fill, s), SvgPlanner.Plan(placed, cut, s) }, profile);
            var lines = file.Lines.ToList();

            Assert.Single(lines, l => l == profile.HomeXYCommand.Split('\n')[0]);
            Assert.Single(lines, l => l == profile.EndCommands.Split('\n')[0]);
            int half = lines.FindIndex(l => l.StartsWith("M106 S128"));
            int full = lines.FindIndex(l => l.StartsWith("M106 S255"));
            Assert.True(half >= 0 && full > half, "Erst 50 %, dann 100 %.");
            Assert.Equal(lines.Count - 1, lines.FindLastIndex(l => l == profile.EndCommands.Split('\n')[0]));
        }

        [Fact]
        public void Programs_SplitOnToolChange_UnlessTheMachineCanChangeInTheProgram()
        {
            var tools = new[] { Tool.Laser, Tool.Laser, Tool.Spindle, Tool.Laser };

            var split = SvgPlanner.Programs(tools, MachineProfile.Default with { ToolChangeCommand = "" });
            var together = SvgPlanner.Programs(tools, MachineProfile.Default with { ToolChangeCommand = "M0" });

            Assert.Equal(new[] { new[] { 0, 1 }, new[] { 2 }, new[] { 3 } }, split.Select(g => g.ToArray()));
            Assert.Single(together);
        }

        [Fact]
        public void Editing_NewShapeStaysWhereItWasDrawn_AndOldShapesDoNotMove()
        {
            var placement = new SvgPlacementSettings { OffsetX = 10, OffsetY = 10, Scale = 50 };
            var drawing = Drawing();
            var before = SvgPlanner.Place(drawing, placement).Bounds;

            // Ein Rechteck links unter dem Motiv, auf der Maschine von (0, 0) bis (4, 2).
            var a = SvgEditing.ToDocument(new Point2D(0, 0), drawing, placement);
            var b = SvgEditing.ToDocument(new Point2D(4, 2), drawing, placement);
            var changed = SvgEditing.Add(drawing, SvgEditing.CreateShape(ShapeKind.Rectangle, a, b, true, Red));
            SvgEditing.KeepInPlace(drawing, changed, placement);
            var placed = SvgPlanner.Place(changed, placement);

            var rect = Bounds2D.Of(placed.Paths[^1].Subpaths[0].Points);
            Assert.Equal((0.0, 0.0, 4.0, 2.0), (Math.Round(rect.MinX, 6), Math.Round(rect.MinY, 6), Math.Round(rect.MaxX, 6), Math.Round(rect.MaxY, 6)));
            var old = Bounds2D.Of(placed.Paths.Take(placed.Paths.Count - 1).SelectMany(p => p.Subpaths).SelectMany(l => l.Points));
            Assert.Equal(before.MinX, old.MinX, 6);
            Assert.Equal(before.MinY, old.MinY, 6);
        }

        [Fact]
        public void Editing_HitTestFindsFilledAreasAndLines()
        {
            var drawing = Drawing();
            var rect = drawing.Paths.Select((p, i) => (p, i)).Single(x => x.p.IsFill).i;
            var center = Bounds2D.Of(drawing.Paths[rect].Subpaths[0].Points).Center;

            Assert.Equal(rect, SvgEditing.HitTest(drawing, center, 0.5));
            Assert.Equal(-1, SvgEditing.HitTest(drawing, new Point2D(-50, -50), 0.5));
        }

        [Fact]
        public void Export_KeepsCoordinatesBelowAndLeftOfTheOrigin()
        {
            var shapes = new VectorDrawing("t", new[]
            {
                SvgEditing.CreateShape(ShapeKind.Rectangle, new Point2D(-7, -5), new Point2D(10, 3), false, Black),
                SvgEditing.CreateShape(ShapeKind.Line, new Point2D(2, 8), new Point2D(30, 12), false, Blue),
            });
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbmf-export-" + Guid.NewGuid().ToString("N") + ".svg");
            try
            {
                SvgExporter.Save(shapes, path);
                var back = SvgImporter.Load(path).Bounds;

                Assert.Equal((-7.0, -5.0, 30.0, 12.0), (Math.Round(back.MinX, 3), Math.Round(back.MinY, 3), Math.Round(back.MaxX, 3), Math.Round(back.MaxY, 3)));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void Export_WritesAnSvgThatReadsBackTheSame()
        {
            var shapes = new VectorDrawing("t", new[]
            {
                SvgEditing.CreateShape(ShapeKind.Circle, new Point2D(20, 20), new Point2D(25, 20), true, Red),
                SvgEditing.CreateShape(ShapeKind.Line, new Point2D(5, 5), new Point2D(35, 5), false, Blue),
                SvgEditing.CreateShape(ShapeKind.Ellipse, new Point2D(30, 30), new Point2D(40, 36), false, Black),
            });
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbmf-export-" + Guid.NewGuid().ToString("N") + ".svg");
            try
            {
                SvgExporter.Save(shapes, path);
                var back = SvgImporter.Load(path);

                Assert.Equal(new[] { Black, Blue, Red }, back.Colors);
                Assert.Equal(shapes.Bounds.MinX, back.Bounds.MinX, 2);
                Assert.Equal(shapes.Bounds.MaxY, back.Bounds.MaxY, 2);
                // Der Kreis ist ein Vieleck mit höchstens 0,01 mm Abweichung.
                Assert.InRange(Area(SvgPlanner.Fills(back, Red)), Math.PI * 25 - 0.3, Math.PI * 25);
                Assert.Equal(new[] { false, true, false }.OrderBy(x => x), back.Paths.Select(p => p.IsFill).OrderBy(x => x));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
