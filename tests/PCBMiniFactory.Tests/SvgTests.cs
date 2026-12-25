using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using PCBMiniFactory.Workflow;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>
    /// Laser and mill SVG. The test file is 60 × 40 mm and has three colours: a black rectangle of 20 × 10 mm
    /// (filled), a red circle with radius 8 mm (line only) and a blue open line of 20 mm.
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

        /// <summary>Plans a section with changed settings.</summary>
        private static StepOutput Plan<T>(Action<T> change, Action<SvgSettings> settings = null, MachineProfile profile = null) where T : ISvgStepSettings, new()
        {
            var s = Settings(settings);
            var section = new T();
            change?.Invoke(section);
            return SvgPlanner.Plan(SvgPlanner.Place(Drawing(), s.Placement), section, s, profile ?? MachineProfile.Default);
        }

        private static double Area(System.Collections.Generic.IEnumerable<Polygon> polygons) =>
            polygons.Sum(p => PolygonOperations.SignedArea(p));

        [Fact]
        public void Load_ReadsFillsAndLinesWithColorsInMillimetres()
        {
            var drawing = Drawing();

            Assert.Equal(new[] { Black, Blue, Red }, drawing.Colors);
            // Y up: the line at y = 30 from the top lies 10 mm above the bottom edge.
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
        public void LaserLines_Cut_FollowsEveryLine_ButNoAreaEdge()
        {
            var output = Plan<SvgLaserLineSettings>(s => s.Passes = 2);

            Assert.Equal(Tool.Laser, output.Tool);
            Assert.Equal(4, output.Paths.Count);
            // Circle about 50.3 mm, line 20 mm; two passes. The rectangle is an area.
            Assert.Equal(2 * (2 * Math.PI * 8 + 20), output.PathLength, 0);
        }

        [Fact]
        public void LaserFill_Cut_FollowsOnlyTheAreaEdge()
        {
            var output = Plan<SvgLaserFillSettings>(s => { s.Work = SvgLaserWork.Cut; s.Passes = 2; });

            Assert.Equal(2, output.Paths.Count);
            Assert.Equal(2 * 60, output.PathLength, 3);
        }

        [Fact]
        public void LaserLines_Engrave_HatchesClosedLines_AndTracesOpenOnes()
        {
            var circle = Plan<SvgLaserLineSettings>(s => { s.Color = Red; s.Work = SvgLaserWork.Engrave; });
            // The circle with radius 8 is filled completely: path length × spot width is its area.
            Assert.InRange(circle.PathLength * 0.075, Math.PI * 64 * 0.97, Math.PI * 64 * 1.03);

            var line = Plan<SvgLaserLineSettings>(s => { s.Color = Blue; s.Work = SvgLaserWork.Engrave; });
            Assert.Equal(20, line.PathLength, 3);

            var traced = Plan<SvgLaserLineSettings>(s => { s.Work = SvgLaserWork.Engrave; s.HatchRest = false; });
            Assert.Equal(2 * Math.PI * 8 + 20, traced.PathLength, 0);
        }

        [Fact]
        public void LaserLines_Engrave_KeepsClosedLinesInsideOthersFree()
        {
            DrawingPath Line(double from, double to) => Drawing().Paths.First(p => !p.IsFill) with { Color = Red, Subpaths = new[] { Square(from, to) } };
            var drawing = new VectorDrawing("Ring", new[] { Line(0, 20), Line(5, 15) });
            var s = Settings();

            var output = SvgPlanner.Plan(drawing, new SvgLaserLineSettings { Work = SvgLaserWork.Engrave }, s, MachineProfile.Default);

            Assert.InRange(output.PathLength * 0.075, 300 * 0.97, 300 * 1.03);
            Assert.DoesNotContain(output.Paths.SelectMany(p => p.Points), p => p.X > 5.01 && p.X < 14.99 && p.Y > 5.01 && p.Y < 14.99);
        }

        [Fact]
        public void LaserStep_EngravesBeforeCutting()
        {
            var s = Settings();
            var step = SvgStep.Create(SvgOperation.Laser);
            // Cut the area, engrave one line, leave out the other.
            SvgObjects.Store(step, Works(Drawing(), p => p.IsFill ? SvgObjectWork.Cut : p.Color == Red ? SvgObjectWork.Engrave : SvgObjectWork.Off));

            var plan = SvgPlanner.Plan(Placed(), step, s, MachineProfile.Default, source: Drawing());
            Assert.Equal(new[] { SvgLaserWork.Engrave, SvgLaserWork.Cut }, plan.Select(o => ((ISvgLaserSection)o.Settings).Work));
            // The circle is traced, the rectangle cut along its edge.
            Assert.Equal(2 * Math.PI * 8, plan[0].Output.PathLength, 0);
            Assert.Equal(60, plan[1].Output.PathLength, 3);
        }

        private static List<SvgObjectSetting> Works(VectorDrawing drawing, Func<DrawingPath, SvgObjectWork> work) => drawing.Paths.Select(p =>
        {
            var o = SvgObjectSetting.Default(p);
            o.Work = work(p);
            return o;
        }).ToList();

        [Fact]
        public void Objects_WithoutAChoice_FillsAreEngraved_LinesAreCut()
        {
            var step = SvgStep.Create(SvgOperation.Laser);
            var groups = SvgObjects.Groups(step, Drawing(), Settings());

            Assert.Equal(new[] { SvgLaserWork.Engrave, SvgLaserWork.Cut }, groups.Select(g => g.Section.Work));
            Assert.Equal(new[] { 1, 2 }, groups.Select(g => g.Indices.Count));
        }

        [Fact]
        public void Objects_KeepTheirWork_AfterSavingReorderingAndMoving_OthersGetTheProposal()
        {
            var drawing = Drawing();
            var s = Settings();
            var step = SvgStep.Create(SvgOperation.Laser);
            int red = drawing.Paths.ToList().FindIndex(p => p.Color == Red);
            var circle = SvgObjects.Resolve(step, drawing, s)[red];
            SvgObjects.Choose(circle, SvgObjectWork.Custom, step, s);
            (circle.Lines.Work, circle.Lines.HatchRest, circle.Lines.OwnValues, circle.Lines.Feed) = (SvgLaserWork.Engrave, true, true, 777);
            SvgObjects.Store(step, new[] { circle });

            // Saved as SVG (rounded), reordered and with a new object in front.
            string file = System.IO.Path.GetTempFileName();
            try
            {
                var extra = SvgEditing.CreateShape(ShapeKind.Rectangle, new Point2D(1, 1), new Point2D(3, 3), false, Red);
                SvgExporter.Save(new VectorDrawing("x", drawing.Paths.Reverse().Prepend(extra).ToList()), file);
                var again = SvgImporter.Load(file);
                var works = SvgObjects.Resolve(step, again, s);
                Assert.Equal(777, works.Single(o => o.Work == SvgObjectWork.Custom).Lines.Feed);
                Assert.Equal(SvgObjectWork.Cut, works[0].Work);
            }
            finally { System.IO.File.Delete(file); }

            // Moved: the processing comes along, and the old place stays known for "Undo".
            var moved = SvgEditing.Translate(drawing.Paths[red], new Point2D(5, 7));
            SvgObjects.Carry(step, drawing.Paths[red], moved);
            Assert.Equal(777, SvgObjects.Resolve(step, SvgEditing.Replace(drawing, red, moved), s)[red].Lines.Feed);
            Assert.Equal(777, SvgObjects.Resolve(step, drawing, s)[red].Lines.Feed);
        }

        private static SvgSettings WithLaserSteps(int count) =>
            Settings(x => x.Steps = Enumerable.Range(0, count).Select(_ => SvgStep.Create(SvgOperation.Laser)).ToList());

        [Fact]
        public void ObjectFile_EverySvgHasItsOwnChoice()
        {
            var dir = System.IO.Directory.CreateTempSubdirectory();
            string A = System.IO.Path.Combine(dir.FullName, "a.svg"), B = System.IO.Path.Combine(dir.FullName, "b.svg");
            try
            {
                var drawing = Drawing();
                var s = WithLaserSteps(2);
                SvgObjectFile.Open(null, drawing, s);
                new SvgObjectFile().Save(A, s);
                Assert.Empty(dir.GetFiles());

                var custom = Works(drawing, _ => SvgObjectWork.Off);
                SvgObjects.Choose(custom[0], SvgObjectWork.Custom, s.Steps[1], s);
                custom[0].Custom.Feed = 777;
                SvgObjects.Store(s.Steps[1], custom);
                new SvgObjectFile().Save(A, s);

                // The same objects in another file: suggestion. There are no choices left in the settings.
                SvgObjectFile.Open(SvgObjectFile.Load(B), drawing, s);
                Assert.All(s.Steps, step => Assert.All(SvgObjects.Resolve(step, drawing, s), o => Assert.True(o.IsProposal)));
                Assert.DoesNotContain("777", s.ToJson());

                // Back to the first one, after a restart and with the steps in a different order. A copied step starts anew here.
                s = SvgSettings.FromJson(s.ToJson());
                s.Steps.Reverse();
                s.Steps.Add(s.Steps[0].Clone());
                var file = SvgObjectFile.Load(A);
                SvgObjectFile.Open(file, drawing, s);
                Assert.Equal(777, SvgObjects.Resolve(s.Steps[0], drawing, s)[0].Custom.Feed);
                Assert.All(s.Steps.Skip(1), step => Assert.Empty(step.Objects));

                // Whatever belongs to a step unknown here stays in the file.
                int id = s.Steps[0].Id;
                s.Steps.RemoveAt(0);
                file.Save(A, s);
                Assert.Equal(drawing.Paths.Count, SvgObjectFile.Load(A).LaserSteps[id].Count);
                s.Steps.Add(SvgStep.Create(SvgOperation.Laser));
                SvgObjectFile.Open(SvgObjectFile.Load(A), drawing, s);
                Assert.All(s.Steps, step => Assert.Empty(step.Objects));
            }
            finally { dir.Delete(true); }
        }

        [Fact]
        public void ObjectFile_SharedChoiceFromBefore_MovesToTheFirstSvgThatHasTheObjects()
        {
            var drawing = Drawing();
            var s = WithLaserSteps(1);
            var other = SvgEditing.Translate(drawing.Paths[0], new Point2D(50, 0));
            SvgObjects.Store(s.Steps[0], Works(new VectorDrawing("x", drawing.Paths.Append(other).ToList()), _ => SvgObjectWork.Off));
            SvgObjectFile.KeepInSettings(s);
            s = SvgSettings.FromJson(s.ToJson());
            Assert.False(s.HadLaserSections);

            SvgObjectFile.Open(null, drawing, s);
            Assert.All(SvgObjects.Resolve(s.Steps[0], drawing, s), o => Assert.Equal(SvgObjectWork.Off, o.Work));
            Assert.Single(s.Steps[0].StoredObjects);

            SvgObjectFile.Open(null, drawing, s);
            Assert.Empty(s.Steps[0].Objects);
        }

        [Fact]
        public void Objects_Reset_GivesTheProposal_AndKeepsCustomValues()
        {
            var s = WithLaserSteps(1);
            var step = s.Steps[0];
            var drawing = Drawing();
            var works = Works(drawing, _ => SvgObjectWork.Off);
            SvgObjects.Choose(works[0], SvgObjectWork.Custom, step, s);
            works[0].Custom.Feed = 777;
            SvgObjects.Store(step, works);

            SvgObjects.Reset(step, drawing, s);

            var after = SvgObjects.Resolve(step, drawing, s);
            Assert.All(after, o => Assert.True(o.IsProposal));
            SvgObjects.Choose(after[0], SvgObjectWork.Custom, step, s);
            Assert.Equal(777, after[0].Custom.Feed);
        }

        [Fact]
        public void Objects_CustomStartsWithWhatWasThere_AndKeepsItsValuesWhenSwitchedOff()
        {
            var s = Settings(x => x.Placement.Material = "Wood");
            var step = SvgStep.Create(SvgOperation.Laser);
            var drawing = Drawing();
            foreach (var o in SvgObjects.Resolve(step, drawing, s))
            {
                var before = System.Text.Json.JsonSerializer.Serialize<object>(SvgObjects.Effective(o, step, s));
                SvgObjects.Choose(o, SvgObjectWork.Custom, step, s);
                Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize<object>(SvgObjects.Effective(o, step, s)));

                (o.Custom.OwnValues, o.Custom.Feed) = (true, 321);
                SvgObjects.Choose(o, SvgObjectWork.Off, step, s);
                Assert.Null(SvgObjects.Effective(o, step, s));
                SvgObjects.Choose(o, SvgObjectWork.Custom, step, s);
                Assert.Equal(321, SvgObjects.Effective(o, step, s).Feed);
            }
        }

        [Fact]
        public void Objects_CutWithDifferentValues_TheOutlineComesLast()
        {
            DrawingPath Line(double from, double to) => Drawing().Paths.First(p => !p.IsFill) with { Color = Red, Subpaths = new[] { Square(from, to) } };
            var drawing = new VectorDrawing("Teil", new[] { Line(0, 20), Line(5, 15) });
            var s = Settings();
            var step = SvgStep.Create(SvgOperation.Laser);
            var hole = SvgObjects.Resolve(step, drawing, s)[1];
            SvgObjects.Choose(hole, SvgObjectWork.Custom, step, s);
            hole.Lines.Feed = 123;
            SvgObjects.Store(step, new[] { hole });

            Assert.Equal(new[] { 1, 0 }, SvgPlanner.Plan(drawing, step, s, MachineProfile.Default).Select(o => o.Objects.Single()));
        }

        // Material, area (work, hatch), lines (work, hatch, colour)
        [Theory]
        [InlineData("Wood", SvgLaserWork.Engrave, false, SvgLaserWork.Engrave, false, "All")]
        [InlineData("Wood", SvgLaserWork.Engrave, true, SvgLaserWork.Cut, true, Red)]
        [InlineData(SvgMaterial.None, SvgLaserWork.Engrave, true, SvgLaserWork.Engrave, true, "All")]
        [InlineData(SvgMaterial.None, SvgLaserWork.Cut, true, SvgLaserWork.Engrave, false, Blue)]
        public void OldSections_MoveToTheObjects_AndLaserTheSame(string material, SvgLaserWork fillWork, bool fillHatch, SvgLaserWork lineWork, bool lineHatch, string color)
        {
            var s = Settings(x => x.Placement.Material = material);
            var fill = new SvgLaserFillSettings { Work = fillWork, HatchRest = fillHatch, ContourPasses = fillHatch ? 1 : 3, Feed = 1111, Power = 11, HatchSpacing = 200 };
            var lines = new SvgLaserLineSettings { Work = lineWork, HatchRest = lineHatch, Color = color, Feed = 2222, Power = 22, Passes = 2 };
            var step = new SvgStep { Operation = SvgOperation.Laser, LaserFill = fill, LaserLines = lines };
            var placed = SvgPlanner.Place(Drawing(), s.Placement);
            // As before: the sections one after the other, engraving first.
            var before = new ISvgLaserSection[] { fill, lines }.OrderBy(x => x.Work).Select(x => SvgPlanner.Plan(placed, x, s, MachineProfile.Default)).ToList();

            Assert.True(SvgObjects.Bind(step, Drawing(), s));
            Assert.False(SvgObjects.Bind(step, Drawing(), s));
            var after = SvgPlanner.Plan(placed, step, s, MachineProfile.Default, source: Drawing());

            Assert.Equal(StepOutput.BuildGCode(before, MachineProfile.Default).Lines, StepOutput.BuildGCode(after.Select(o => o.Output).ToList(), MachineProfile.Default).Lines);
        }

        [Fact]
        public void OldChoiceOfValues_BecomesEngraveOrCut_TracedLinesStayTraced()
        {
            var s = SvgSettings.FromJson(@"{ ""Materials"": [], ""Steps"": [
                { ""Operation"": ""Laser"", ""LaserFill"": { ""Values"": ""Engrave"", ""HatchRest"": false, ""ContourPasses"": 3 }, ""LaserLines"": { ""Values"": ""Engrave"" } },
                { ""Operation"": ""Laser"", ""LaserFill"": { ""Values"": ""Own"" }, ""LaserLines"": { ""Values"": ""Cut"" } } ] }");

            var (first, second) = (s.Steps[0], s.Steps[1]);
            Assert.Equal((SvgLaserWork.Engrave, false, 3), (first.LaserFill.Work, first.LaserFill.HatchRest, first.LaserFill.ContourPasses));
            Assert.Equal((SvgLaserWork.Engrave, false), (first.LaserLines.Work, first.LaserLines.HatchRest));
            Assert.Equal((SvgLaserWork.Engrave, SvgLaserWork.Cut), (second.LaserFill.Work, second.LaserLines.Work));
            Assert.DoesNotContain("\"Values\"", s.ToJson());

            // Only the first time: whatever is switched on afterwards stays.
            first.LaserLines.HatchRest = true;
            Assert.True(SvgSettings.FromJson(s.ToJson()).Steps[0].LaserLines.HatchRest);
        }

        [Fact]
        public void LaserFill_HatchesOnlyTheFilledAreaAndUsesPower()
        {
            var output = Plan<SvgLaserFillSettings>(s => s.Power = 50, profile: MachineProfile.Default with { LaserSpotWidth = 0.5 });
            var lines = output.BuildGCode(MachineProfile.Default).Lines;

            Assert.True(output.Paths.SelectMany(p => p.Points).All(p => p.X >= -1e-6 && p.X <= 20 + 1e-6 && p.Y >= 15 - 1e-6 && p.Y <= 25 + 1e-6));
            Assert.Contains(lines, l => l.StartsWith("M106 S128"));
        }

        [Fact]
        public void SpacingAbove100_IsAllowed_ForLaserAndPocket()
        {
            var normal = Plan<SvgLaserFillSettings>(s => s.HatchSpacing = 100);
            var wide = Plan<SvgLaserFillSettings>(s => s.HatchSpacing = 400);
            Assert.Equal((0.075, 0.075), (normal.LineWidth, wide.LineWidth));
            Assert.InRange(normal.PathLength / wide.PathLength, 3, 4.1);
            Assert.NotEmpty(Plan<SvgPocketSettings>(s => { s.ToolDiameter = 1; s.Depth = 0.5; s.Stepover = 200; }).Paths);
        }

        [Fact]
        public void HatchAngle_AndPowerMode_ComeFromTheMachine()
        {
            var a350 = MachineProfile.SnapmakerA350T;
            var turned = a350 with { HatchAngle = 90 };
            Assert.NotEqual(Plan<SvgLaserFillSettings>(null, profile: a350).Paths.Count, Plan<SvgLaserFillSettings>(null, profile: turned).Paths.Count);
            static void Pocket(SvgPocketSettings s) { s.ToolDiameter = 1; s.Depth = 0.5; }
            Assert.NotEqual(Plan<SvgPocketSettings>(Pocket, profile: a350).Paths.Count, Plan<SvgPocketSettings>(Pocket, profile: turned).Paths.Count);

            static bool Constant(StepOutput output, MachineProfile p) => output.BuildGCode(p).Lines.Contains("M3 S0");
            foreach (var p in new[] { a350, a350 with { EngraveConstantPower = true, CutConstantPower = false } })
            {
                Assert.Equal(p.EngraveConstantPower, Constant(Plan<SvgLaserFillSettings>(null, profile: p), p));
                Assert.Equal(p.CutConstantPower, Constant(Plan<SvgLaserLineSettings>(null, profile: p), p));
                Assert.Equal(p.EngraveConstantPower, Constant(Plan<SvgLaserLineSettings>(s => s.Work = SvgLaserWork.Engrave, profile: p), p));
            }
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
            // First the whole upper layer, then the lower one.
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
                red.LaserLines.Work = SvgLaserWork.Engrave;
                s.Steps.Add(cut);
                s.Steps.Add(red);
                s.Presets.Add(new SvgPreset { Name = "Alu", Tool = SvgPresetTool.Mill, Feed = 90, PlungeFeed = 15 });
                s.Materials.Add(new SvgMaterial { Name = "Pappe", EngraveFeed = 900, EngravePower = 35, CutFeed = 450, CutPower = 80, Note = "grau" });
                s.Placement.Material = "Pappe";
            });

            var copy = SvgSettings.FromJson(settings.ToJson());

            Assert.Equal(SvgOrigin.Center, copy.Placement.Origin);
            Assert.Equal(new[] { SvgOperation.MillCut, SvgOperation.Laser }, copy.Steps.Select(s => s.Operation));
            Assert.Equal(CutSide.Inside, copy.Steps[0].MillCut.Side);
            Assert.Null(copy.Steps[0].LaserFill);
            Assert.Equal((false, 1234), (copy.Steps[1].LaserFill.Enabled, copy.Steps[1].LaserFill.Feed));
            Assert.Equal((true, Red, SvgLaserWork.Engrave), (copy.Steps[1].LaserLines.Enabled, copy.Steps[1].LaserLines.Color, copy.Steps[1].LaserLines.Work));
            Assert.False(copy.WasMigrated || copy.HadLaserPresets);
            Assert.Equal(15, copy.FindPreset("Alu").PlungeFeed);
            var m = copy.SelectedMaterial;
            Assert.Equal(("Pappe", 900, 35.0, 450, 80.0, "grau"), (m.Name, m.EngraveFeed, m.EngravePower, m.CutFeed, m.CutPower, m.Note));
            Assert.Equal(copy.ToJson(), settings.ToJson());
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
            Assert.Equal((Black, 1234, 42.0), (fill.Color, fill.Feed, fill.Power));
            Assert.Equal(2, s.Steps.Single(x => x.Operation == SvgOperation.MillCut).MillCut.TabCount);
            Assert.Equal(4, s.Placement.MaterialHeight);
            Assert.NotEmpty(s.Presets);
            // The old form is not written again.
            Assert.DoesNotContain("\"Enabled\": {", s.ToJson());
            var laser = new SvgSettings().Steps[0];
            Assert.Equal((true, false), (laser.LaserFill.Enabled, laser.LaserLines.Enabled));
        }

        /// <summary>As the app wrote them before the conversion: two laser steps and a check mark per step.</summary>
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
            // Every value of the old file is in its new place, including those of the milling steps.
            using var before = System.Text.Json.JsonDocument.Parse(TwoLaserSteps);
            using var after = System.Text.Json.JsonDocument.Parse(s.ToJson());
            var oldSteps = before.RootElement.GetProperty("Steps").EnumerateArray().ToList();
            var newSteps = after.RootElement.GetProperty("Steps").EnumerateArray().ToList();
            foreach (var (old, target) in new[] { (0, 0), (1, 0), (2, 1), (3, 2) })
            {
                string name = oldSteps[old].GetProperty("Operation").GetString();
                foreach (var value in oldSteps[old].GetProperty(name).EnumerateObject().Where(v => v.Name is not ("Preset" or "LineWidth" or "HatchAngle" or "ConstantPower" or "Side" or "Kerf")))
                    Assert.Equal(value.Value.ToString() is "Alle" ? SvgSettings.AllColors : value.Value.ToString(), newSteps[target].GetProperty(name).GetProperty(value.Name).ToString());
                Assert.False(newSteps[target].TryGetProperty("Enabled", out _));
            }
            Assert.True(s.Steps[0].LaserFill.Enabled && s.Steps[0].LaserLines.Enabled);
            Assert.Equal((-13.6, 21.6, 18.2), (s.Placement.OffsetX, s.Placement.OffsetY, s.Placement.MaterialHeight));
            var wood = s.Materials.Single(m => m.Name == "Mein Holz");
            Assert.Equal((700, 55.0, 700, 55.0, "Buche"), (wood.EngraveFeed, wood.EngravePower, wood.CutFeed, wood.CutPower, wood.Note));
            Assert.Empty(s.Presets);
            Assert.False(SvgSettings.FromJson(s.ToJson()).WasMigrated);
        }

        [Theory]
        // Check marks of the old steps (F: areas, L: lines, lower case: unchecked) and the sections of the new laser steps.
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
                Assert.Equal(TwoLaserSteps, System.IO.File.ReadAllText(SvgSettings.PresetBackupPath(path)));

                Assert.Single(SvgSettings.LoadOrDefault(path).Steps, x => x.Operation == SvgOperation.Laser);
                Assert.Equal(TwoLaserSteps, System.IO.File.ReadAllText(backup));
            }
            finally { System.IO.Directory.Delete(folder, true); }
        }

        [Fact]
        public void LaserStep_FillsFirstThenLines_SwitchedOffObjectsAreSkipped()
        {
            var s = Settings();
            var placed = SvgPlanner.Place(Drawing(), s.Placement);
            var step = SvgStep.Create(SvgOperation.Laser);

            var both = SvgPlanner.Plan(placed, step, s, MachineProfile.Default);
            Assert.Equal(new[] { SvgLaserWork.Engrave, SvgLaserWork.Cut }, both.Select(o => ((ISvgLaserSection)o.Settings).Work));

            // Playback runs both one after the other, without jumping back to the start.
            var moves = StepOutput.Simulate(both.Select(o => o.Output).ToList(), MachineProfile.Default);
            Assert.All(Enumerable.Range(1, moves.Count - 1), i => Assert.Equal(moves[i - 1].To, moves[i].From));
            Assert.Equal(new[] { step.LaserFill.Feed, step.LaserLines.Feed }, moves.Where(m => m.LaserOn && !m.Rapid).Select(m => m.Feed).Distinct());

            SvgObjects.Store(step, Works(placed, p => p.IsFill ? SvgObjectWork.Off : SvgObjectWork.Cut));
            Assert.Equal(2, Assert.Single(SvgPlanner.Plan(placed, step, s, MachineProfile.Default)).Objects.Count);

            SvgObjects.Store(step, Works(placed, _ => SvgObjectWork.Off));
            Assert.Empty(SvgPlanner.Plan(placed, step, s, MachineProfile.Default));
        }

        [Fact]
        public void Material_SuppliesFeedAndPower_ForEngravingAndCutting()
        {
            var settings = Settings(s => s.Materials.Add(new SvgMaterial { Name = "Sperrholz", EngraveFeed = 1800, EngravePower = 30, CutFeed = 250, CutPower = 90 }));
            var step = SvgStep.Create(SvgOperation.Laser);
            (step.LaserFill.Feed, step.LaserFill.Power, step.LaserLines.Feed, step.LaserLines.Power) = (1111, 11, 2222, 22);
            (int, double, int) Fill() => SvgPlanner.Speeds(step.LaserFill, settings);
            (int, double, int) Lines() => SvgPlanner.Speeds(step.LaserLines, settings);

            // Without a material the step's own values.
            Assert.Equal(((1111, 11.0, 0), (2222, 22.0, 0)), (Fill(), Lines()));

            // Areas are engraved, lines cut, without changing anything in the step.
            settings.Placement.Material = "Sperrholz";
            Assert.Equal(((1800, 30.0, 0), (250, 90.0, 0)), (Fill(), Lines()));
            var lines = SvgPlanner.Plan(SvgPlanner.Place(Drawing(), settings.Placement), step, settings, MachineProfile.Default)[0].Output.BuildGCode(MachineProfile.Default).Lines;
            Assert.Contains(lines, l => l.Contains("F1800"));

            (step.LaserFill.Work, step.LaserLines.Work) = (SvgLaserWork.Cut, SvgLaserWork.Engrave);
            Assert.Equal(((250, 90.0, 0), (1800, 30.0, 0)), (Fill(), Lines()));
        }

        [Fact]
        public void Material_SuppliesPasses_WithFocusPerPass()
        {
            void Use(SvgSettings s)
            {
                s.Materials.Add(new SvgMaterial { Name = "Poplar", EngravePasses = 2, CutPasses = 3 });
                s.Placement.Material = "Poplar";
            }
            StepOutput Lines(SvgLaserWork work) => Plan<SvgLaserLineSettings>(x => { x.Color = Blue; x.Passes = 5; x.Thickness = 3; x.Work = work; }, Use);
            int one = Plan<SvgLaserLineSettings>(x => x.Color = Blue).Paths.Count;
            Assert.Equal((3 * one, 2 * one), (Lines(SvgLaserWork.Cut).Paths.Count, Lines(SvgLaserWork.Engrave).Paths.Count));
            Assert.Equal(2 * Plan<SvgLaserFillSettings>(null).Paths.Count, Plan<SvgLaserFillSettings>(null, Use).Paths.Count);

            // Three passes, each 1 mm deeper.
            var profile = MachineProfile.Default with { LaserFocusHeight = 20 };
            Assert.Equal(new[] { 23.0, 22, 21 }, Lines(SvgLaserWork.Cut).Simulate(profile).Where(m => m.LaserOn).Select(m => m.Z).Distinct());
        }

        [Fact]
        public void PassesOfTheSteps_MoveIntoTheSelectedMaterial()
        {
            const string old = @"{ ""Placement"": { ""Material"": ""Holz"" },
                ""Steps"": [ { ""Operation"": ""Laser"", ""LaserFill"": { ""Values"": ""Engrave"", ""Passes"": 2 }, ""LaserLines"": { ""Values"": ""Cut"", ""Passes"": 4 } },
                             { ""Operation"": ""Laser"", ""LaserFill"": { ""Enabled"": false, ""Passes"": 9 }, ""LaserLines"": { ""Values"": ""Cut"", ""Enabled"": false, ""Passes"": 7 } } ],
                ""Materials"": [ { ""Name"": ""Holz"", ""CutFeed"": 250 }, { ""Name"": ""Pappe"" } ] }";

            var s = SvgSettings.FromJson(old);

            Assert.Equal((250, 2, 4), (s.Materials[0].CutFeed, s.Materials[0].EngravePasses, s.Materials[0].CutPasses));
            Assert.Equal((1, 1), (s.Materials[1].EngravePasses, s.Materials[1].CutPasses));
            Assert.Equal((2, 4), (SvgPlanner.Passes(s.Steps[0].LaserFill, s), SvgPlanner.Passes(s.Steps[0].LaserLines, s)));

            // Only once: afterwards what is in the material counts.
            s.Materials[0].CutPasses = 1;
            Assert.Equal(1, SvgSettings.FromJson(s.ToJson()).Materials[0].CutPasses);
        }

        [Fact]
        public void GermanWordsInOldFiles_AreUnderstood()
        {
            const string old = @"{ ""Placement"": { ""Material"": ""Kein Material"" }, ""Materials"": [ { ""Name"": ""Alle"" } ],
                ""Steps"": [ { ""Operation"": ""Laser"", ""LaserFill"": { ""Color"": ""Alle"" }, ""LaserLines"": { ""Color"": ""#FF0000"" } },
                             { ""Operation"": ""MillCut"", ""MillCut"": { ""Color"": ""Alle"", ""Preset"": ""Eigene Werte"", ""Feed"": 321 } } ] }";

            var s = SvgSettings.FromJson(old);

            Assert.Equal(SvgMaterial.None, s.Placement.Material);
            Assert.Null(s.SelectedMaterial);
            Assert.Equal((SvgSettings.AllColors, "#FF0000"), (s.Steps[0].LaserFill.Color, s.Steps[0].LaserLines.Color));
            Assert.Equal((SvgSettings.AllColors, SvgPreset.Custom, 321), (s.Steps[1].MillCut.Color, s.Steps[1].MillCut.Preset, s.Steps[1].MillCut.Feed));
            // A name the user chose is left alone.
            Assert.Equal("Alle", s.Materials[0].Name);
            Assert.DoesNotContain("Eigene Werte", s.ToJson());
        }

        [Fact]
        public void Material_RenameAndRemove_KeepTheSelectionValid()
        {
            var s = Settings(x => x.Materials.Add(new SvgMaterial { Name = "Pappe" }));
            var paper = s.Materials[^1];
            s.Placement.Material = "Pappe";

            paper.Name = "Wood"; // already exists
            s.RenameMaterial(paper, "Pappe");
            Assert.Equal(("Wood 2", "Wood 2"), (paper.Name, s.Placement.Material));
            Assert.Same(paper, s.SelectedMaterial);
            Assert.NotEqual(SvgMaterial.None, s.UniqueMaterialName(SvgMaterial.None));

            s.RemoveMaterial(paper);
            Assert.Null(s.SelectedMaterial);

            s.Placement.Material = "Does not exist";
            Assert.Contains("Does not exist", Assert.ThrowsAny<Exception>(() => SvgPlanner.Speeds(new SvgLaserFillSettings(), s)).Message);
        }

        [Fact]
        public void LaserPresets_BecomeMaterials_NothingIsLost_NothingLasersDifferently()
        {
            // This is what the file looked like last: areas with the preset "Schneiden", with own values underneath.
            const string old = @"{ ""Steps"": [ { ""Operation"": ""Laser"",
                ""LaserFill"": { ""Enabled"": true, ""Preset"": ""Schneiden"", ""Feed"": 2000, ""Power"": 25 },
                ""LaserLines"": { ""Enabled"": false, ""Preset"": ""Eigene Werte"", ""Feed"": 600, ""Power"": 100 } },
                { ""Operation"": ""MillCut"", ""MillCut"": { ""Preset"": ""Holz"" } } ],
              ""Presets"": [
                { ""Name"": ""Schneiden"", ""Tool"": ""Laser"", ""Feed"": 200, ""Power"": 100, ""Note"": ""Sperrholz 3 mm mit mehreren Durchgängen"" },
                { ""Name"": ""Gravieren"", ""Tool"": ""Laser"", ""Feed"": 1700, ""Power"": 60, ""Note"": ""geändert"" },
                { ""Name"": ""Holz"", ""Tool"": ""Mill"", ""Feed"": 400, ""PlungeFeed"": 80 } ] }";

            var s = SvgSettings.FromJson(old);

            Assert.True(s.HadLaserPresets);
            Assert.Equal(SvgMaterial.None, s.Placement.Material);
            Assert.Equal((200, 100.0, 0), SvgPlanner.Speeds(s.Steps[0].LaserFill, s));
            Assert.Equal((600, 100.0, 0), SvgPlanner.Speeds(s.Steps[0].LaserLines, s));
            Assert.Equal((400, 0.0, 80), SvgPlanner.Speeds(s.Steps[1].MillCut, s));
            // Unchanged defaults are dropped, changed ones stay as a material, as do the hidden own values.
            Assert.Equal(new[] { "Wood", "Gravieren", "Earlier values" }, s.Materials.Select(m => m.Name));
            Assert.Equal((1700, 60.0, "geändert"), (s.Materials[1].EngraveFeed, s.Materials[1].EngravePower, s.Materials[1].Note));
            Assert.Equal((2000, 25.0, 600, 100.0), (s.Materials[2].EngraveFeed, s.Materials[2].EngravePower, s.Materials[2].CutFeed, s.Materials[2].CutPower));
            Assert.Equal("Holz", Assert.Single(s.Presets).Name);
            var again = SvgSettings.FromJson(s.ToJson());
            Assert.False(again.HadLaserPresets);
            Assert.Equal(s.ToJson(), again.ToJson());
        }

        [Fact]
        public void MillPreset_SuppliesFeed_AndDetachKeepsTheValues()
        {
            var settings = Settings(s => s.Presets.Add(new SvgPreset { Name = "Half", Tool = SvgPresetTool.Mill, Feed = 777, PlungeFeed = 44 }));
            var step = SvgStep.Create(SvgOperation.MillCut);
            step.MillCut.Preset = "Half";
            settings.Steps = new System.Collections.Generic.List<SvgStep> { step };
            Assert.Equal((777, 0.0, 44), SvgPlanner.Speeds(step.MillCut, settings));

            settings.RenamePreset("Half", "Plywood");
            Assert.Equal("Plywood", step.MillCut.Preset);
            Assert.Contains("Plywood", Assert.ThrowsAny<Exception>(() => SvgPlanner.Speeds(step.MillCut, settings)).Message);

            settings.Presets[^1].Name = "Plywood";
            settings.DetachPreset(settings.Presets[^1]);
            Assert.Equal((SvgPreset.Custom, 777, 44), (step.MillCut.Preset, step.MillCut.Feed, step.MillCut.PlungeFeed));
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
            step.LaserLines.Power = 100;
            var profile = MachineProfile.Default;

            var file = StepOutput.BuildGCode(SvgPlanner.Plan(placed, step, s, MachineProfile.Default).Select(o => o.Output).ToList(), profile);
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

            // A rectangle to the lower left of the artwork, on the machine from (0, 0) to (4, 2).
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
                // The circle is a polygon with at most 0.01 mm deviation.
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
