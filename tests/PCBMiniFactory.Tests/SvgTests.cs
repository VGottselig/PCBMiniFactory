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

        /// <summary>Plant einen Bereich mit geänderten Einstellungen.</summary>
        private static StepOutput Plan<T>(Action<T> change, Action<SvgSettings> settings = null) where T : ISvgStepSettings, new()
        {
            var s = Settings(settings);
            var section = new T();
            change?.Invoke(section);
            return SvgPlanner.Plan(SvgPlanner.Place(Drawing(), s.Placement), section, s);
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
            var output = Plan<SvgLaserLineSettings>(s => s.Passes = 2);

            Assert.Equal(Tool.Laser, output.Tool);
            Assert.Equal(6, output.Paths.Count);
            // Rechteck 60 mm, Kreis rund 50,3 mm, Linie 20 mm; zwei Durchgänge.
            Assert.Equal(2 * (60 + 2 * Math.PI * 8 + 20), output.PathLength, 0);
        }

        [Fact]
        public void LaserFill_HatchesOnlyTheFilledAreaAndUsesPower()
        {
            var output = Plan<SvgLaserFillSettings>(s => { s.LineWidth = 0.5; s.Power = 50; });
            var lines = output.BuildGCode(MachineProfile.Default).Lines;

            Assert.True(output.Paths.SelectMany(p => p.Points).All(p => p.X >= -1e-6 && p.X <= 20 + 1e-6 && p.Y >= 15 - 1e-6 && p.Y <= 25 + 1e-6));
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
        }

        [Fact]
        public void MillCut_Outside_KeepsThePartSizeAndLeavesTabs()
        {
            var output = Plan<SvgCutSettings>(s => { s.Color = Red; s.ToolDiameter = 2; s.TabCount = 3; });

            Assert.Equal(Tool.Spindle, output.Tool);
            var circle = Assert.Single(output.Paths);
            var center = Bounds2D.Of(circle.Points).Center;
            Assert.All(circle.Points, p => Assert.InRange(Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y)), 8.99, 9.01));
            Assert.Equal(3, output.Tabs.Count);
        }

        [Fact]
        public void MillCut_OpenLinesAreCutOnTheLine()
        {
            var output = Plan<SvgCutSettings>(s => { s.Color = Blue; s.TabCount = 0; });

            var line = Assert.Single(output.Paths);
            Assert.Equal(20, output.PathLength, 3);
            Assert.Equal(line.Points[0].Y, line.Points[^1].Y, 6);
        }

        [Fact]
        public void MillPocket_ClearsLayerByLayerDownToTheDepth()
        {
            var output = Plan<SvgPocketSettings>(s =>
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
            var moves = Plan<SvgEngraveSettings>(s => { s.Depth = 0.3; s.DepthPerPass = 0.3; }, s => s.Placement.MaterialHeight = 3)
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
                cut.MillCut.Side = CutSide.Inside;
                var red = SvgStep.Create(SvgOperation.Laser);
                red.LaserFill.Enabled = false;
                red.LaserFill.Feed = 1234;
                red.LaserLines.Enabled = true;
                red.LaserLines.Color = Red;
                red.LaserLines.Preset = "Schneiden";
                s.Steps.Add(cut);
                s.Steps.Add(red);
                s.Presets.Add(new SvgPreset { Name = "Pappe", Tool = SvgPresetTool.Laser, Feed = 900, Power = 35 });
            });

            var copy = SvgSettings.FromJson(settings.ToJson());

            Assert.Equal(SvgOrigin.Center, copy.Placement.Origin);
            Assert.Equal(new[] { SvgOperation.MillCut, SvgOperation.Laser }, copy.Steps.Select(s => s.Operation));
            Assert.Equal(CutSide.Inside, copy.Steps[0].MillCut.Side);
            Assert.Null(copy.Steps[0].LaserFill);
            Assert.Equal((false, 1234), (copy.Steps[1].LaserFill.Enabled, copy.Steps[1].LaserFill.Feed));
            Assert.Equal((true, Red, "Schneiden"), (copy.Steps[1].LaserLines.Enabled, copy.Steps[1].LaserLines.Color, copy.Steps[1].LaserLines.Preset));
            Assert.False(copy.WasMigrated);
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

            Assert.Equal(SvgStep.Operations, s.Steps.Select(x => x.Operation));
            var fill = s.Steps[0].LaserFill;
            Assert.Equal((Black, 1234, 42.0, SvgPreset.Custom), (fill.Color, fill.Feed, fill.Power, fill.Preset));
            Assert.Equal(2, s.Steps.Single(x => x.Operation == SvgOperation.MillCut).MillCut.TabCount);
            Assert.Equal(4, s.Placement.MaterialHeight);
            Assert.NotEmpty(s.Presets);
            // Die alte Form wird nicht wieder geschrieben.
            Assert.DoesNotContain("\"Enabled\": {", s.ToJson());
            var laser = new SvgSettings().Steps[0];
            Assert.Equal((true, false), (laser.LaserFill.Enabled, laser.LaserLines.Enabled));
        }

        /// <summary>Wie die App sie bis zum Umbau geschrieben hat: zwei Laserschritte und ein Haken je Schritt.</summary>
        private const string TwoLaserSteps = @"{
            ""Placement"": { ""Origin"": ""Document"", ""OffsetX"": -13.6, ""OffsetY"": 21.6, ""Scale"": 100, ""MaterialHeight"": 18.2 },
            ""Steps"": [
              { ""Operation"": ""LaserFill"", ""Enabled"": true, ""LaserFill"": { ""Color"": ""Alle"", ""Preset"": ""Eigene Werte"", ""LineWidth"": 0.075, ""ContourPasses"": 1, ""HatchRest"": true, ""HatchAngle"": 0, ""HatchSpacing"": 100, ""ConstantPower"": true, ""Passes"": 1, ""Feed"": 2000, ""Power"": 25 } },
              { ""Operation"": ""LaserLines"", ""Enabled"": true, ""LaserLines"": { ""Color"": ""#0000FF"", ""Preset"": ""Eigene Werte"", ""Side"": ""OnLine"", ""Kerf"": 0.1, ""Passes"": 1, ""Thickness"": 3, ""ConstantPower"": true, ""Feed"": 600, ""Power"": 100 } },
              { ""Operation"": ""MillEngrave"", ""Enabled"": false, ""MillEngrave"": { ""Color"": ""#00A000"", ""ToolDiameter"": 0.3, ""Feed"": 500 } },
              { ""Operation"": ""MillCut"", ""Enabled"": false, ""MillCut"": { ""TabCount"": 4, ""ExtraDepth"": 0.2 } } ],
            ""Presets"": [ { ""Name"": ""Mein Holz"", ""Tool"": ""Laser"", ""Feed"": 700, ""Power"": 55, ""Note"": ""Buche"" } ] }";

        [Fact]
        public void Settings_TwoLaserStepsBecomeOne_EveryValueKept()
        {
            var s = SvgSettings.FromJson(TwoLaserSteps);

            Assert.True(s.WasMigrated);
            Assert.Equal(new[] { SvgOperation.Laser, SvgOperation.MillEngrave, SvgOperation.MillCut }, s.Steps.Select(x => x.Operation));
            // Jeder Wert der alten Datei steht am neuen Platz, auch die der Frässchritte.
            using var before = System.Text.Json.JsonDocument.Parse(TwoLaserSteps);
            using var after = System.Text.Json.JsonDocument.Parse(s.ToJson());
            var oldSteps = before.RootElement.GetProperty("Steps").EnumerateArray().ToList();
            var newSteps = after.RootElement.GetProperty("Steps").EnumerateArray().ToList();
            foreach (var (old, target) in new[] { (0, 0), (1, 0), (2, 1), (3, 2) })
            {
                string name = oldSteps[old].GetProperty("Operation").GetString();
                foreach (var value in oldSteps[old].GetProperty(name).EnumerateObject())
                    Assert.Equal(value.Value.ToString(), newSteps[target].GetProperty(name).GetProperty(value.Name).ToString());
                Assert.False(newSteps[target].TryGetProperty("Enabled", out _));
            }
            Assert.True(s.Steps[0].LaserFill.Enabled && s.Steps[0].LaserLines.Enabled);
            Assert.Equal((-13.6, 21.6, 18.2), (s.Placement.OffsetX, s.Placement.OffsetY, s.Placement.MaterialHeight));
            Assert.Equal(("Mein Holz", 700, 55.0, "Buche"), (s.Presets.Single().Name, s.Presets[0].Feed, s.Presets[0].Power, s.Presets[0].Note));
            Assert.False(SvgSettings.FromJson(s.ToJson()).WasMigrated);
        }

        [Theory]
        // Haken der alten Schritte (F: Flächen, L: Linien, klein: ohne Haken) und die Bereiche der neuen Laserschritte.
        [InlineData("FL", "FL")]
        [InlineData("Fl", "F")]
        [InlineData("fL", "L")]
        [InlineData("fl", "FL")]
        [InlineData("L", "L")]
        [InlineData("f", "F")]
        [InlineData("LF", "L F")]
        [InlineData("FLFl", "FL F")]
        [InlineData("FFL", "F FL")]
        public void Settings_OldTicksBecomeSectionSwitches(string old, string expected)
        {
            string steps = string.Join(",", old.Select((c, i) => char.ToUpper(c) == 'F'
                ? "{\"Operation\":\"LaserFill\",\"Enabled\":" + (char.IsUpper(c) ? "true" : "false") + ",\"LaserFill\":{\"Feed\":" + (100 + i) + "}}"
                : "{\"Operation\":\"LaserLines\",\"Enabled\":" + (char.IsUpper(c) ? "true" : "false") + ",\"LaserLines\":{\"Feed\":" + (100 + i) + "}}"));

            var s = SvgSettings.FromJson("{\"Steps\":[" + steps + "]}");

            Assert.Equal(expected, string.Join(" ", s.Steps.Select(x => (x.LaserFill.Enabled ? "F" : "") + (x.LaserLines.Enabled ? "L" : ""))));
            var feeds = s.Steps.SelectMany(x => new[] { x.LaserFill.Feed, x.LaserLines.Feed }).ToList();
            Assert.All(Enumerable.Range(0, old.Length), i => Assert.Contains(100 + i, feeds));
        }

        [Fact]
        public void LoadOrDefault_KeepsTheOldFileOnce()
        {
            string folder = System.IO.Directory.CreateTempSubdirectory("svg-test").FullName;
            try
            {
                string path = System.IO.Path.Combine(folder, "svg.json"), backup = SvgSettings.BackupPath(path);
                System.IO.File.WriteAllText(path, TwoLaserSteps);

                SvgSettings.LoadOrDefault(path).Save(path);
                Assert.Equal(TwoLaserSteps, System.IO.File.ReadAllText(backup));

                Assert.Single(SvgSettings.LoadOrDefault(path).Steps, x => x.Operation == SvgOperation.Laser);
                Assert.Equal(TwoLaserSteps, System.IO.File.ReadAllText(backup));
            }
            finally { System.IO.Directory.Delete(folder, true); }
        }

        [Fact]
        public void LaserStep_FillsFirstThenLines_SwitchedOffSectionsAreSkipped()
        {
            var s = Settings();
            var placed = SvgPlanner.Place(Drawing(), s.Placement);
            var step = SvgStep.Create(SvgOperation.Laser);
            step.LaserLines.Enabled = true;

            var both = SvgPlanner.Plan(placed, step, s);
            Assert.Equal(new ISvgStepSettings[] { step.LaserFill, step.LaserLines }, both.Select(o => o.Settings));

            // Die Wiedergabe fährt beide nacheinander, ohne Sprung zurück zum Anfang.
            var moves = StepOutput.Simulate(both.Select(o => o.Output).ToList(), MachineProfile.Default);
            Assert.All(Enumerable.Range(1, moves.Count - 1), i => Assert.Equal(moves[i - 1].To, moves[i].From));
            Assert.Equal(new[] { step.LaserFill.Feed, step.LaserLines.Feed }, moves.Where(m => m.LaserOn && !m.Rapid).Select(m => m.Feed).Distinct());

            step.LaserFill.Enabled = false;
            Assert.Same(step.LaserLines, Assert.Single(SvgPlanner.Plan(placed, step, s)).Settings);

            step.LaserLines.Enabled = false;
            Assert.Empty(SvgPlanner.Plan(placed, step, s));
        }

        [Fact]
        public void Preset_SuppliesFeedAndPower_AndDetachKeepsTheValues()
        {
            var settings = Settings(s => s.Presets.Add(new SvgPreset { Name = "Halb", Tool = SvgPresetTool.Laser, Feed = 777, Power = 50 }));
            var step = SvgStep.Create(SvgOperation.Laser);
            step.LaserFill.Preset = "Halb";
            // Auch ein abgeschalteter Bereich folgt der Vorlage.
            step.LaserLines.Preset = "Halb";
            settings.Steps = new System.Collections.Generic.List<SvgStep> { step };

            var lines = SvgPlanner.Plan(SvgPlanner.Place(Drawing(), settings.Placement), step, settings).Single().Output.BuildGCode(MachineProfile.Default).Lines;
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
            Assert.Contains(lines, l => l.Contains("F777"));

            settings.RenamePreset(SvgPresetTool.Laser, "Halb", "Hälfte");
            Assert.Equal(("Hälfte", "Hälfte"), (step.LaserFill.Preset, step.LaserLines.Preset));

            settings.DetachPreset(settings.Presets[^1], SvgPresetTool.Laser, "Hälfte");
            var own = step.LaserFill;
            Assert.Equal((SvgPreset.Custom, 777, 50.0), (own.Preset, own.Feed, own.Power));
            Assert.Equal((SvgPreset.Custom, 777, 50.0), (step.LaserLines.Preset, step.LaserLines.Feed, step.LaserLines.Power));
        }

        [Fact]
        public void Preset_Missing_IsAnError()
        {
            var ex = Assert.ThrowsAny<Exception>(() => Plan<SvgLaserFillSettings>(s => s.Preset = "Gibt es nicht"));
            Assert.Contains("Gibt es nicht", ex.Message);
        }

        [Fact]
        public void LaserLines_SeveralPasses_LowerTheFocusEachPass()
        {
            var profile = MachineProfile.Default with { LaserFocusHeight = 20 };
            var output = Plan<SvgLaserLineSettings>(s => { s.Color = Blue; s.Passes = 3; s.Thickness = 3; }, s => s.Placement.MaterialHeight = 3);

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
                Plan<SvgLaserLineSettings>(s => { s.Passes = 2; s.Thickness = 5; }, s => s.Placement.MaterialHeight = 3));
        }

        [Fact]
        public void LaserStep_OneProgram_StartOnceEndOnce_EachWithItsPower()
        {
            var s = Settings();
            var placed = SvgPlanner.Place(Drawing(), s.Placement);
            var step = SvgStep.Create(SvgOperation.Laser);
            step.LaserFill.Power = 50;
            step.LaserLines.Enabled = true;
            step.LaserLines.Color = Red;
            step.LaserLines.Power = 100;
            var profile = MachineProfile.Default;

            var file = StepOutput.BuildGCode(SvgPlanner.Plan(placed, step, s).Select(o => o.Output).ToList(), profile);
            var lines = file.Lines.ToList();

            Assert.Single(lines, l => l == profile.HomeXYCommand.Split('\n')[0]);
            Assert.Single(lines, l => l == profile.EndCommands.Split('\n')[0]);
            int half = lines.FindIndex(l => l.StartsWith("M106 S128"));
            int full = lines.FindIndex(l => l.StartsWith("M106 S255"));
            Assert.True(half >= 0 && full > half, "Erst 50 %, dann 100 %.");
            Assert.Equal(lines.Count - 1, lines.FindLastIndex(l => l == profile.EndCommands.Split('\n')[0]));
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
