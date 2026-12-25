using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using PCBMiniFactory.Workflow;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class WorkflowTests
    {
        private static readonly Lazy<BoardData> FullBoard = new Lazy<BoardData>(() => GerberBoard.LoadBoardData(TestData.Fixture("full_board")));

        /// <summary>Pads and holes of the test board in Gerber coordinates. The board is 20 × 15 mm, centre (10, 7.5).</summary>
        private static readonly Point2D[] Pads = { new(5, 5), new(15, 5), new(15, 10), new(5, 10) };

        /// <summary>Default pins: centre (175, 175), one pair with 90 mm distance, 3 mm.</summary>
        private static readonly PinLayout Pins = PinLayout.From(MachineProfile.Default);

        /// <summary>Gerber coordinate of the top side on the machine: board centre to pin centre.</summary>
        private static Point2D Top(Point2D p) => new Point2D(p.X - 10 + 175, p.Y - 7.5 + 175);

        private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        private static ProcessPlan Plan(Action<ProcessSettings> configure = null, PinLayout pins = null)
        {
            pins ??= Pins;
            var settings = new ProcessSettings();
            ProcessPlan.ChooseBlank(FullBoard.Value, settings, pins);
            configure?.Invoke(settings);
            return ProcessPlan.Create(FullBoard.Value, settings, pins);
        }

        private static StepOutput Output(ProcessPlan plan, StepKind kind, BoardSide side = BoardSide.Both, MachineProfile profile = null)
        {
            var step = plan.Steps.Single(s => s.Kind == kind && (side == BoardSide.Both || s.Side == side));
            return StepPlanner.Plan(plan, step, profile ?? MachineProfile.Default);
        }

        // ---------- Starting directly ----------

        [Fact]
        public void DirectStart_KeepsFocusOnTheSurfaceOfEveryLaserStep()
        {
            // The head is already on the surface at the start; any height other than 0 would be out of focus or a collision.
            var plan = Plan(s => { s.Job.MaterialHeight = 1.6; s.Paste.FoilThickness = 0.12; });
            var steps = plan.Steps.Where(s => s.ToolFor(plan.Settings) == Tool.Laser).ToList();

            Assert.Contains(steps, s => s.Kind == StepKind.Copper);
            Assert.Contains(steps, s => s.Kind == StepKind.PasteStencil);
            foreach (var step in steps)
            {
                double thickness = step.MaterialHeightFor(plan.Settings);
                Assert.Equal(step.Kind == StepKind.PasteStencil ? 0.12 : 1.6, thickness);
                var file = StepPlanner.Plan(plan, step, MachineProfile.SnapmakerA350T).BuildGCode(MachineProfile.SnapmakerA350T.ForDirectStart(thickness));
                Assert.True(double.IsNaN(file.Statistics.MinZ) || Math.Abs(file.Statistics.MinZ) < 0.001, step + ": Z " + file.Statistics.MinZ);
                Assert.True(double.IsNaN(file.Statistics.MaxZ) || Math.Abs(file.Statistics.MaxZ) < 0.001, step + ": Z " + file.Statistics.MaxZ);
            }
        }

        // ---------- Import ----------

        [Fact]
        public void Import_ReadsAllLayersOfFullBoard()
        {
            var board = FullBoard.Value;

            Assert.True(board.HasLayer(LayerKind.Copper, BoardSide.Top));
            Assert.True(board.HasLayer(LayerKind.Copper, BoardSide.Bottom));
            Assert.True(board.HasLayer(LayerKind.SolderMask, BoardSide.Top));
            Assert.True(board.HasLayer(LayerKind.SolderMask, BoardSide.Bottom));
            Assert.True(board.HasLayer(LayerKind.Silk, BoardSide.Top));
            Assert.False(board.HasLayer(LayerKind.Silk, BoardSide.Bottom));
            Assert.True(board.HasOutline);
            Assert.True(board.IsDoubleSided);
        }

        [Fact]
        public void Import_FindsDrillCentersAndDiameter()
        {
            var drills = FullBoard.Value.Drills;

            Assert.Equal(4, drills.Count);
            Assert.All(drills, d => Assert.Equal(0.8, d.Diameter, 2));
            foreach (var pad in Pads)
                Assert.Contains(drills, d => Distance(d.Center, pad) < 0.01);
        }

        [Fact]
        public void Import_BoundsComeFromOutline()
        {
            var b = FullBoard.Value.Bounds;

            Assert.Equal(0, b.MinX, 1);
            Assert.Equal(0, b.MinY, 1);
            Assert.Equal(20, b.MaxX, 1);
            Assert.Equal(15, b.MaxY, 1);
        }

        // ---------- Steps ----------

        [Fact]
        public void Plan_HasPreparationFirst_ThenStepsInWorkingOrder()
        {
            var steps = Plan().Steps.Select(s => (s.Kind, s.Side)).ToList();

            Assert.Equal(new[]
            {
                (StepKind.TableHoles, BoardSide.Both),
                (StepKind.BlankHoles, BoardSide.Both),
                (StepKind.Copper, BoardSide.Top),
                (StepKind.Copper, BoardSide.Bottom),
                (StepKind.SolderMask, BoardSide.Top),
                (StepKind.SolderMask, BoardSide.Bottom),
                (StepKind.Silk, BoardSide.Top),
                (StepKind.Drill, BoardSide.Both),
                (StepKind.PasteStencil, BoardSide.Top),
                (StepKind.Outline, BoardSide.Both),
            }, steps);
        }

        [Fact]
        public void Plan_BottomSilkAndPaste_GetTheirOwnMirroredSteps()
        {
            using (var temp = new TestData.TempDirectory())
            {
                foreach (var file in Directory.GetFiles(TestData.Fixture("full_board")))
                    File.Copy(file, Path.Combine(temp.Path, Path.GetFileName(file)));
                // Silkscreen and paste on the bottom side as well.
                File.Copy(TestData.Fixture("full_board", "board.gto"), Path.Combine(temp.Path, "board.gbo"));
                File.Copy(TestData.Fixture("full_board", "board.gtp"), Path.Combine(temp.Path, "board.gbp"));

                var board = GerberBoard.LoadBoardData(temp.Path);
                var settings = new ProcessSettings();
                ProcessPlan.ChooseBlank(board, settings, Pins);
                var plan = ProcessPlan.Create(board, settings, Pins);

                var silk = plan.Steps.Where(s => s.Kind == StepKind.Silk).Select(s => s.Side).ToList();
                var paste = plan.Steps.Where(s => s.Kind == StepKind.PasteStencil).Select(s => s.Side).ToList();
                Assert.Equal(new[] { BoardSide.Top, BoardSide.Bottom }, silk);
                Assert.Equal(new[] { BoardSide.Top, BoardSide.Bottom }, paste);

                // The bottom silkscreen is mirrored: the line from x = 2 to 8 becomes x = 12 to 18.
                var bottom = StepPlanner.Plan(plan, plan.Steps.Single(s => s.Kind == StepKind.Silk && s.Side == BoardSide.Bottom), MachineProfile.Default);
                var xs = bottom.Paths.SelectMany(p => p.Points).Select(p => p.X).ToList();
                Assert.InRange(xs.Min(), 175 - 10 + 12 - 0.2, 175 - 10 + 12 + 0.2);
                Assert.InRange(xs.Max(), 175 - 10 + 18 - 0.2, 175 - 10 + 18 + 0.2);
            }
        }

        [Fact]
        public void Plan_PreparationHasNoNumber_BoardStepsAreNumbered()
        {
            var steps = Plan().Steps;

            Assert.All(steps.Where(s => s.IsPreparation), s => Assert.Equal(0, s.Number));
            var board = steps.Where(s => !s.IsPreparation).ToList();
            Assert.Equal(Enumerable.Range(1, board.Count), board.Select(s => s.Number));
            Assert.Equal("01_Copper_top", board[0].FileStem);
            Assert.Equal("00_Pre-drill_blank", steps[1].FileStem);
        }

        // ---------- Pins and blanks ----------

        [Fact]
        public void Pins_AreSymmetricAroundCenter()
        {
            Assert.Equal(new[] { new Point2D(175, 130), new Point2D(175, 220) }, Pins.Pins);
            Assert.Equal(3, Pins.Diameter);
        }

        [Fact]
        public void Pins_ParseSizesAndSpacings()
        {
            var blanks = PinLayout.ParseBlanks("160 x 100; 80×100\n50 X 160 mm; 12,5x30");

            Assert.Equal(new[] { new Blank(160, 100), new Blank(80, 100), new Blank(50, 160), new Blank(12.5, 30) }, blanks);
            Assert.Equal(new[] { 90.0, 150.0 }, PinLayout.ParseNumbers("90; 150", "Pin distances"));
            Assert.Throws<FormatException>(() => PinLayout.ParseBlanks("160 mal 100"));
            Assert.Throws<FormatException>(() => PinLayout.ParseNumbers("90; -5", "Pin distances"));
        }

        [Fact]
        public void Blank_GetsHolesForEveryPinUnderIt()
        {
            var pins = new PinLayout(new Point2D(0, 0), new[] { 90.0, 150.0 }, 3, PinLayout.ParseBlanks("50 x 160; 80 x 100"));

            Assert.Equal(new[] { -75.0, -45.0, 45.0, 75.0 }, pins.OffsetsUnder(new Blank(50, 160)));
            Assert.Equal(new[] { -45.0, 45.0 }, pins.OffsetsUnder(new Blank(80, 100)));
        }

        [Fact]
        public void Blank_UsableAreaEndsBeforeTheInnerPins()
        {
            // Pins at ±45, radius 1.5, distance 1: along the axis 2 · 42.5 = 85 mm.
            Assert.Equal((158.0, 85.0), Pins.UsableSize(new Blank(160, 100)));
            Assert.Equal((48.0, 85.0), Pins.UsableSize(new Blank(50, 160)));
        }

        [Fact]
        public void Blank_ChoosesSmallestThatFits_AndRotatesIfNeeded()
        {
            Assert.Equal((new Blank(80, 100), false), Pins.BestFit(21, 16));
            // 30 wide and 120 long only fits rotated, as 120 × 30 on 160 × 100.
            Assert.Equal((new Blank(160, 100), true), Pins.BestFit(30, 120));
            Assert.Null(Pins.BestFit(170, 90));
        }

        [Fact]
        public void Blank_TooSmall_GivesFitProblem()
        {
            var placement = Plan(s => s.Job.Blank = new Blank(50, 160).Name).Placement;
            Assert.Null(placement.FitProblem);

            var tooSmall = new PinLayout(Pins.Center, new[] { 90.0 }, 3, new[] { new Blank(15, 100) });
            var plan = ProcessPlan.Create(FullBoard.Value, new ProcessSettings { Job = { Blank = new Blank(15, 100).Name } }, tooSmall);
            Assert.Contains("extends beyond the blank", plan.Placement.FitProblem);
        }

        // ---------- Position ----------

        [Fact]
        public void Placement_PutsBoardCenterOnPinCenter()
        {
            var placement = Plan().Placement;

            Assert.Equal(new Point2D(175, 175), placement.Map(new Point2D(10, 7.5), BoardSide.Top));
            Assert.Equal(new Point2D(175, 175), placement.Map(new Point2D(10, 7.5), BoardSide.Bottom));
            Assert.Equal(Top(new Point2D(5, 5)), placement.Map(new Point2D(5, 5), BoardSide.Top));
        }

        [Fact]
        public void Placement_BottomIsMirrorImageOfTop_AroundPinAxis()
        {
            var placement = Plan().Placement;

            foreach (var p in Pads)
            {
                // After flipping around the pin axis, a point of the top side lies where the bottom side expects it.
                Point2D top = placement.Map(p, BoardSide.Top);
                Point2D bottom = placement.Map(p, BoardSide.Bottom);
                Assert.Equal(2 * 175 - top.X, bottom.X, 9);
                Assert.Equal(top.Y, bottom.Y, 9);
            }
        }

        [Fact]
        public void Placement_Rotate_TurnsBoardByNinetyDegrees()
        {
            var placement = Plan(s => s.Job.Rotate = true).Placement;

            // The right edge of the board (x = 20) faces up after rotating.
            Assert.Equal(185, placement.Map(new Point2D(20, 7.5), BoardSide.Top).Y, 9);
            Assert.Equal(175, placement.Map(new Point2D(20, 7.5), BoardSide.Top).X, 9);
            Assert.Equal(15 + 1, placement.BoardWidth, 9);
            Assert.Equal(20 + 1, placement.BoardLength, 9);
        }

        [Fact]
        public void Placement_Offset_MovesBoard_AndFlipsToOtherSideOfAxis()
        {
            var placement = Plan(s => { s.Job.Blank = new Blank(160, 100).Name; s.Job.OffsetX = 40; s.Job.OffsetY = -5; }).Placement;

            Assert.Equal(new Point2D(215, 170), placement.Map(new Point2D(10, 7.5), BoardSide.Top));
            // After flipping around the pin axis the board lies on the other side.
            Assert.Equal(new Point2D(135, 170), placement.Map(new Point2D(10, 7.5), BoardSide.Bottom));
            foreach (var p in Pads)
                Assert.Equal(2 * 175 - placement.Map(p, BoardSide.Top).X, placement.Map(p, BoardSide.Bottom).X, 9);
            Assert.Null(placement.FitProblem);
        }

        [Fact]
        public void Placement_Offset_BesideTheAxis_AllowsBoardsLongerThanThePinGap()
        {
            // Beside the pin axis the 160 × 100 blank is free over almost its whole length: 98 instead of 85 mm.
            var pins = Pins;
            var blank = new Blank(160, 100);

            Assert.Null(pins.FitProblem(blank, new Bounds2D(10, -47, 50, 47)));
            Assert.Contains("alignment pin", pins.FitProblem(blank, new Bounds2D(-20, -47, 20, 47)));
            Assert.Contains("extends beyond", pins.FitProblem(blank, new Bounds2D(60, -10, 90, 10)));
        }

        [Fact]
        public void Placement_Offset_OverAPin_GivesFitProblem()
        {
            var placement = Plan(s => { s.Job.Blank = new Blank(160, 100).Name; s.Job.OffsetY = 40; }).Placement;

            Assert.Contains("alignment pin", placement.FitProblem);
        }

        [Fact]
        public void Blank_KeepOrChoose_KeepsFittingOffset_AndCentersOtherwise()
        {
            var settings = new ProcessSettings();
            settings.Job.Blank = new Blank(160, 100).Name;
            settings.Job.OffsetX = 50;

            Assert.True(ProcessPlan.KeepOrChooseBlank(FullBoard.Value, settings, Pins));
            Assert.Equal(50, settings.Job.OffsetX);

            settings.Job.OffsetX = 200;
            Assert.True(ProcessPlan.KeepOrChooseBlank(FullBoard.Value, settings, Pins));
            Assert.Equal(0, settings.Job.OffsetX);
            Assert.Equal("160 × 100", settings.Job.Blank);
        }

        [Fact]
        public void Placement_AllBoardStepsStayOnTheBlank_AndOffThePins()
        {
            var plan = Plan(s => s.Outline.ToolDiameter = 2);
            var blank = plan.Placement.BlankBounds;

            foreach (var step in plan.Steps.Where(s => !s.IsPreparation))
            {
                var output = StepPlanner.Plan(plan, step, MachineProfile.Default);
                var points = output.Paths.SelectMany(p => p.Points).Concat(output.Holes.Select(h => h.Center)).ToList();
                Assert.All(points, p =>
                {
                    Assert.InRange(p.X, blank.MinX, blank.MaxX);
                    Assert.InRange(p.Y, blank.MinY, blank.MaxY);
                    // The stencil cuts the pin holes too, on purpose.
                    if (step.Kind != StepKind.PasteStencil)
                        Assert.True(Pins.Pins.Min(pin => Distance(pin, p)) > 1.5 + 1, step + ": " + p);
                });
            }
        }

        // ---------- Preparation ----------

        [Fact]
        public void TableHoles_DrillAllPins()
        {
            var output = Output(Plan(), StepKind.TableHoles);

            Assert.Equal(Pins.Pins, output.Holes.Select(h => h.Center));
            Assert.All(output.Holes, h => Assert.Equal(3, h.Diameter));
        }

        [Fact]
        public void BlankHoles_HaveExactPinSpacing_AtTheDrillingSpot()
        {
            var output = Output(Plan(s => { s.BlankHoles.OffsetX = -85; s.BlankHoles.OffsetY = 3; }), StepKind.BlankHoles);

            Assert.Equal(new[] { new Point2D(90, 133), new Point2D(90, 223) }, output.Holes.Select(h => h.Center));
            Assert.Equal("2 holes (2 × 3 mm)", output.Summary);
        }

        [Fact]
        public void BlankHoles_OnThePins_IsRejected()
        {
            var plan = Plan(s => s.BlankHoles.OffsetX = 0);
            var step = plan.Steps.Single(s => s.Kind == StepKind.BlankHoles);

            var ex = Assert.Throws<InvalidOperationException>(() => StepPlanner.Plan(plan, step, MachineProfile.Default));
            Assert.Contains("alignment pin", ex.Message);
        }

        // ---------- Toolpaths ----------

        [Fact]
        public void Copper_BottomIsMirrored()
        {
            var plan = Plan();
            var top = Output(plan, StepKind.Copper, BoardSide.Top);
            var bottom = Output(plan, StepKind.Copper, BoardSide.Bottom);

            Assert.NotEmpty(top.Paths);
            var s = plan.Settings.Copper;
            var board = FullBoard.Value;
            var area = PolygonOperations.Difference(board.HasOutline ? board.Outline : new[] { PolygonOperations.Rectangle(board.Bounds) },
                board.Layer(LayerKind.Copper, BoardSide.Bottom));
            var unmirrored = StepPlanner.FillArea(area, MachineProfile.Default.LaserSpotWidth, 0, s.HatchSpacing, s.ContourPasses, hatchRest: s.HatchRest);
            // Mirrored at the pin axis x = 175.
            var expected = unmirrored.SelectMany(p => p.Points).Select(p => new Point2D(175 - (p.X - 10), p.Y - 7.5 + 175));
            var actual = bottom.Paths.SelectMany(p => p.Points).ToList();
            Assert.Equal(expected.Count(), actual.Count);
            Assert.All(expected.Zip(actual), e => Assert.True(Distance(e.First, e.Second) < 1e-9));
        }

        /// <summary>Area around the copper, as with "Negative": a frame around the traces, without the traces.</summary>
        private static IReadOnlyList<Polygon> Negative(Bounds2D frame, params Polygon[] copper) =>
            PolygonOperations.Difference(new[] { PolygonOperations.Rectangle(frame) }, copper);

        [Fact]
        public void Copper_Negative_ExposesNarrowGapBetweenTracksCompletely()
        {
            // Two traces with 0.3 mm spacing, 5 contour paths of 0.1 mm, with hatch: the gap must be exposed completely.
            var a = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 1), new Point2D(0, 1) });
            var b = new Polygon(new[] { new Point2D(0, 1.3), new Point2D(10, 1.3), new Point2D(10, 2.3), new Point2D(0, 2.3) });

            var passes = OffsetPolyLinesCalculator.Hatch(Negative(new Bounds2D(-2, -2, 12, 4.3), a, b), 0.1, 0, contourPasses: 5, hatchRest: true).Passes;

            for (double x = 1; x <= 9; x += 0.25)
            {
                for (double y = 1.005; y < 1.3; y += 0.01)
                {
                    var p = new Point2D(x, y);
                    Assert.True(passes.Min(l => DistanceToLine(l, p)) <= 0.05 + 0.01, $"Gap at {p} stays unexposed.");
                }
            }
            // And no path reaches into the copper with its width.
            foreach (var p in passes.SelectMany(l => l.Points))
                Assert.False(p.X > 0.06 && p.X < 9.94 && ((p.Y > 0.05 && p.Y < 0.95) || (p.Y > 1.35 && p.Y < 2.25)), $"Path in the copper at {p}.");
        }

        [Fact]
        public void Copper_Negative_LineEdgeSitsOnCopperEdge()
        {
            var pad = new Polygon(new[] { new Point2D(0, 0), new Point2D(4, 0), new Point2D(4, 4), new Point2D(0, 4) });

            var passes = OffsetPolyLinesCalculator.Hatch(Negative(new Bounds2D(-3, -3, 7, 7), pad), 0.1, 0, contourPasses: 5, hatchRest: false).Passes;

            // The innermost path lies half a line width beside the pad.
            Assert.Equal(0.05, passes.Min(l => DistanceToLine(l, new Point2D(4, 2))), 3);
        }

        [Fact]
        public void Copper_Negative_RingsRunRoundAroundCornersWithoutStrands()
        {
            // One path around an angular pad: exactly half a width away at the corner (round, no spike), no strands.
            var pad = new Polygon(new[] { new Point2D(0, 0), new Point2D(4, 0), new Point2D(4, 4), new Point2D(0, 4) });

            foreach (int n in new[] { 1, 2 })
            {
                var passes = OffsetPolyLinesCalculator.Hatch(Negative(new Bounds2D(-3, -3, 7, 7), pad), 0.1, 0, contourPasses: n, hatchRest: false).Passes;

                Assert.All(passes, l => Assert.Equal(l.Points[0], l.Points[^1]));
                // The arc is a polygon with corners on the circle; the chords lie up to 1 % of the radius inside.
                Assert.InRange(passes.Min(l => DistanceToLine(l, new Point2D(4, 4))), 0.049, 0.0501);
                // No point of a path further than n widths from the pad, except at the frame.
                var ring = passes.Where(l => l.Points.All(p => p.X > -1 && p.X < 5 && p.Y > -1 && p.Y < 5)).SelectMany(l => l.Points);
                Assert.All(ring, p => Assert.True(DistanceToLine(new Polyline(pad.Points.Append(pad.Points[0]).ToList()), p) < n * 0.1 + 1e-3));
            }
        }

        [Fact]
        public void Copper_Negative_WithoutHatch_LeavesTheRestAlone()
        {
            // 3 contour paths of 0.1 mm around the pad: nothing further than 0.3 mm from the pad or the frame, no path in the middle of the rest.
            var pad = new Polygon(new[] { new Point2D(0, 0), new Point2D(4, 0), new Point2D(4, 4), new Point2D(0, 4) });
            var area = Negative(new Bounds2D(-5, -5, 9, 9), pad);

            var rings = OffsetPolyLinesCalculator.Hatch(area, 0.1, 0, contourPasses: 3, hatchRest: false).Passes;
            var hatched = OffsetPolyLinesCalculator.Hatch(area, 0.1, 0, contourPasses: 3, hatchRest: true).Passes;

            Assert.Equal(6, rings.Count);
            Assert.All(rings, l => Assert.Equal(l.Points[0], l.Points[^1]));
            Assert.True(rings.Min(l => DistanceToLine(l, new Point2D(-2.5, 2))) > 1, "There must be no path in the middle of the rest.");
            Assert.True(hatched.Count > rings.Count + 50, "With hatch, the lines in the rest are added.");
            Assert.True(hatched.Min(l => DistanceToLine(l, new Point2D(-2.5, 2))) <= 0.05 + 1e-6);
        }

        [Fact]
        public void Settings_OldIsolationMode_BecomesNegativeWithEnoughContours()
        {
            const string json = "{ \"Copper\": { \"Mode\": \"Isolation\", \"LineWidth\": 0.05, \"IsolationWidth\": 0.25, \"Feed\": 250 }, \"Mask\": { \"OpeningGrow\": 0.12 } }";

            var settings = ProcessSettings.FromJson(json);

            Assert.Equal(CopperMode.ClearAll, settings.Copper.Mode);
            // 0.25 mm isolation with a 0.075 mm laser spot.
            Assert.Equal(4, settings.Copper.ContourPasses);
            Assert.False(settings.Copper.HatchRest);
            Assert.Equal(250, settings.Copper.Feed);
            Assert.Equal(0.12, settings.Mask.OpeningGrow);
        }

        [Fact]
        public void Settings_OldFileWithoutHatchOption_KeepsHatching()
        {
            // Before the option "Hatch the rest" existed, Positive and Negative were always hatched.
            var settings = ProcessSettings.FromJson("{ \"Copper\": { \"Mode\": \"Positive\", \"ContourPasses\": 1 } }");

            Assert.Equal(CopperMode.Positive, settings.Copper.Mode);
            Assert.True(settings.Copper.HatchRest);
            Assert.False(ProcessSettings.FromJson(new ProcessSettings().ToJson()).Copper.HatchRest);
        }

        [Fact]
        public void Settings_OldMaterialHeightPerStep_BecomesTheJobValue()
        {
            const string json = "{ \"TableHoles\": { \"MaterialHeight\": 0, \"DrillDepth\": 6 }, \"Drill\": { \"MaterialHeight\": 1.5 }, \"Outline\": { \"MaterialHeight\": 1.2 } }";

            var settings = ProcessSettings.FromJson(json);

            Assert.Equal(1.2, settings.Job.MaterialHeight);
            Assert.Equal(6, settings.TableHoles.DrillDepth);
            Assert.Equal(0, settings.TableHoles.MaterialHeight);
            Assert.Equal(1.6, ProcessSettings.FromJson("{}").Job.MaterialHeight);
        }

        [Fact]
        public void Laser_WithFocusHeight_MovesToFocusAboveTheSurfaceBeforeBurning()
        {
            var profile = MachineProfile.Default with { LaserFocusHeight = 20 };
            var copper = Output(Plan(s => s.Job.MaterialHeight = 1.5), StepKind.Copper, BoardSide.Top).BuildGCode(profile).Lines.ToList();
            var paste = Output(Plan(s => s.Paste.FoilThickness = 0.2), StepKind.PasteStencil, BoardSide.Top).BuildGCode(profile).Lines.ToList();

            int z = copper.FindIndex(l => l.StartsWith("G1 Z21.5"));
            Assert.InRange(z, 0, copper.FindIndex(l => l.StartsWith("M106")) - 1);
            Assert.Contains(paste, l => l.StartsWith("G1 Z20.2"));
        }

        [Fact]
        public void Laser_WithoutFocusHeight_LeavesZAlone()
        {
            var lines = Output(Plan(), StepKind.Copper, BoardSide.Top).BuildGCode(MachineProfile.Default).Lines;

            Assert.DoesNotContain(lines, l => l.Contains(" Z"));
        }

        [Fact]
        public void Mask_AllButOpenings_KeepsPadsFree()
        {
            var plan = Plan(s => s.Mask.OpeningGrow = 0.05);
            var output = Output(plan, StepKind.SolderMask, BoardSide.Top, MachineProfile.Default with { LaserSpotWidth = 0.1 });

            Assert.NotEmpty(output.Paths);
            var points = output.Paths.SelectMany(p => p.Points).ToList();
            // Opening: radius 1.0 + 0.05 enlargement; the path centre lies half a line width further out.
            Assert.All(points, p => Assert.True(Pads.Min(c => Distance(p, Top(c))) > 1.05 + 0.05 - 0.02));
            // And the paths stay inside the board.
            Assert.All(points, p => Assert.InRange(p.X, 165, 185));
            Assert.All(points, p => Assert.InRange(p.Y, 167.5, 182.5));
        }

        [Fact]
        public void Mask_OpeningsOnly_ExposesOnlyPads()
        {
            var plan = Plan(s => s.Mask.Mode = MaskMode.OpeningsOnly);
            var points = Output(plan, StepKind.SolderMask, BoardSide.Top, MachineProfile.Default with { LaserSpotWidth = 0.1 }).Paths.SelectMany(p => p.Points).ToList();

            Assert.NotEmpty(points);
            Assert.All(points, p => Assert.True(Pads.Min(c => Distance(p, Top(c))) < 1.1));
        }

        [Fact]
        public void Mask_Scrape_MillsPadsJustBelowSurface()
        {
            var plan = Plan(s => { s.Mask.Mode = MaskMode.ScrapeOpenings; s.Mask.ToolDiameter = 0.3; s.Mask.Depth = 0.03; s.Job.MaterialHeight = 1.6; s.Mask.OpeningGrow = 0; });
            var output = Output(plan, StepKind.SolderMask, BoardSide.Top);
            var machine = new SimulatedMachine();

            Assert.Equal(Tool.Spindle, output.Tool);
            Assert.Equal(Tool.Spindle, plan.Steps.Single(s => s.Kind == StepKind.SolderMask && s.Side == BoardSide.Top).ToolFor(plan.Settings));
            MillJob.Run(machine, output.Paths, new MillSettings { MaterialHeight = 1.6, DepthPerPass = 0.03, ExtraDepth = -(1.6 - 0.03) });
            var cutDepths = machine.Moves.Where(m => m.SpindleOn && !m.Rapid && m.From != m.To).Select(m => Math.Round(m.Z, 3)).Distinct();
            Assert.Equal(new[] { 1.57 }, cutDepths);
            Assert.Equal(".gcode", output.BuildGCode(MachineProfile.Default).Extension);
            // Path centre at least the cutter radius inside the opening (radius 1).
            Assert.All(output.Paths.SelectMany(p => p.Points), p => Assert.True(Pads.Min(c => Distance(p, Top(c))) <= 1 - 0.15 + 1e-6));
        }

        [Fact]
        public void PasteStencil_CutsShrunkOpeningsAndPinHoles()
        {
            var plan = Plan(s => { s.Paste.Shrink = 0.05; s.Paste.Kerf = 0.05; s.Paste.Passes = 2; s.Paste.CutPinHoles = true; });
            var output = Output(plan, StepKind.PasteStencil, BoardSide.Top);

            // 4 openings and 2 pin holes, twice each.
            Assert.Equal(12, output.Paths.Count);
            var openings = output.Paths.Where(p => Pads.Any(c => Distance(p.Points[0], Top(c)) < 1)).ToList();
            Assert.Equal(8, openings.Count);
            // Pad radius 0.8, minus 0.05 shrinkage, minus half the kerf width.
            Assert.All(openings.SelectMany(p => p.Points), p => Assert.InRange(Pads.Min(c => Distance(p, Top(c))), 0.72, 0.726));
            foreach (var pin in Pins.Pins)
                Assert.Contains(output.Paths, p => Math.Abs(Distance(p.Points[0], pin) - (1.5 - 0.025)) < 1e-6);
        }

        [Fact]
        public void PasteStencil_WithoutPinHoles_CutsOnlyOpenings()
        {
            var output = Output(Plan(s => { s.Paste.CutPinHoles = false; s.Paste.Passes = 1; }), StepKind.PasteStencil, BoardSide.Top);

            Assert.Equal(4, output.Paths.Count);
        }

        [Fact]
        public void Silk_ThinLines_AreFilled()
        {
            var output = Output(Plan(), StepKind.Silk, BoardSide.Top, MachineProfile.Default with { LaserSpotWidth = 0.05 });

            Assert.NotEmpty(output.Paths);
            // Line at y = 12, width 0.2.
            Assert.All(output.Paths.SelectMany(p => p.Points), p => Assert.InRange(p.Y, 179.35, 179.65));
        }

        [Fact]
        public void Hatch_PutsLineEdgeOnContour()
        {
            var square = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10), new Point2D(0, 10) });

            var passes = OffsetPolyLinesCalculator.Hatch(new[] { square }, 1.0, 0).Passes;

            var all = passes.SelectMany(p => p.Points).ToList();
            Assert.Equal(0.5, all.Min(p => p.X), 6);
            Assert.Equal(9.5, all.Max(p => p.X), 6);
        }

        /// <summary>Checks on a grid that every point of the area is at most half the line width (plus tolerance) away from a path, except right in the corners.</summary>
        private static void AssertFullyCovered(Polygon area, double width, double tolerance) =>
            AssertFullyCovered(area, width, tolerance, OffsetPolyLinesCalculator.Hatch(new[] { area }, width, 0).Passes);

        private static void AssertFullyCovered(Polygon area, double width, double tolerance, IReadOnlyList<Polyline> passes)
        {
            Assert.NotEmpty(passes);
            var b = Bounds2D.Of(area.Points);
            double step = Math.Min(b.Width, b.Height) / 40;
            for (double x = b.MinX + step / 2; x < b.MaxX; x += step)
            {
                for (double y = b.MinY + step / 2; y < b.MaxY; y += step)
                {
                    var p = new Point2D(x, y);
                    if (!Inside(area, p)) continue;
                    // A round tool can never reach completely into outer corners.
                    if (area.Points.Any(v => Distance(v, p) < width)) continue;
                    double d = passes.Min(l => DistanceToLine(l, p));
                    Assert.True(d <= width / 2 + tolerance, $"Point {p} is {d:0.000} mm away from the nearest path.");
                }
            }
        }

        private static bool Inside(Polygon polygon, Point2D p)
        {
            bool inside = false;
            var v = polygon.Points;
            for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
            {
                if ((v[i].Y > p.Y) != (v[j].Y > p.Y) && p.X < (v[j].X - v[i].X) * (p.Y - v[i].Y) / (v[j].Y - v[i].Y) + v[i].X)
                    inside = !inside;
            }
            return inside;
        }

        private static double DistanceToLine(Polyline line, Point2D p)
        {
            double best = double.MaxValue;
            var pts = line.Points;
            for (int i = 1; i < pts.Count; i++)
            {
                Point2D a = pts[i - 1], c = pts[i];
                double dx = c.X - a.X, dy = c.Y - a.Y, len = dx * dx + dy * dy;
                double t = len == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
                best = Math.Min(best, Distance(p, new Point2D(a.X + t * dx, a.Y + t * dy)));
            }
            return best;
        }

        private static Polygon Rect(double w, double h) =>
            new Polygon(new[] { new Point2D(0, 0), new Point2D(w, 0), new Point2D(w, h), new Point2D(0, h) });

        [Fact]
        public void Hatch_ShapeNarrowerThanLine_GetsCenterPass()
        {
            // 0.6 mm wide, line 1 mm: the area used to stay empty.
            AssertFullyCovered(Rect(10, 0.6), 1.0, 0.05);
        }

        [Fact]
        public void Hatch_LeftoverStripInTheMiddle_IsFilled()
        {
            // 2.6 mm wide: two paths at the edge leave 0.6 mm free in the middle.
            AssertFullyCovered(Rect(10, 2.6), 1.0, 0.05);
        }

        [Fact]
        public void Hatch_SeveralContours_NarrowRest_GetsOneContinuousStrandThroughTheMiddle()
        {
            // 2.6 mm wide, line 1 mm: after the first path a 0.6 mm narrow strip remains. It gets exactly one
            // continuous strand on its centre line y = 1.3, no separate pieces.
            var passes = OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 2.6) }, 1.0, 0, contourPasses: 3).Passes;

            var open = passes.Where(p => p.Points[0] != p.Points[^1]).ToList();
            Assert.Single(open);
            Assert.All(open[0].Points, p => Assert.InRange(p.Y, 1.3 - 0.1, 1.3 + 0.1));
            Assert.True(open[0].Points.Max(p => p.X) - open[0].Points.Min(p => p.X) > 7, "The strand must run through the strip.");
        }

        [Fact]
        public void Hatch_SeveralContours_CurvedNarrowBand_GetsOneStrand()
        {
            // A U-shaped band, 2.6 mm wide: a single strand around the bends as well.
            var u = new Polygon(new[]
            {
                new Point2D(0, 0), new Point2D(12, 0), new Point2D(12, 10), new Point2D(9.4, 10), new Point2D(9.4, 2.6),
                new Point2D(2.6, 2.6), new Point2D(2.6, 10), new Point2D(0, 10),
            });

            var passes = OffsetPolyLinesCalculator.Hatch(new[] { u }, 1.0, 0, contourPasses: 3).Passes;

            Assert.Single(passes.Where(p => p.Points[0] != p.Points[^1]));
            AssertFullyCovered(u, 1.0, 0.1, passes);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(45)]
        [InlineData(90)]
        [InlineData(17)]
        public void Hatch_CoversRectangleUAndTriangle(double angle)
        {
            var u = new Polygon(new[]
            {
                new Point2D(0, 0), new Point2D(12, 0), new Point2D(12, 10), new Point2D(9.4, 10), new Point2D(9.4, 2.6),
                new Point2D(2.6, 2.6), new Point2D(2.6, 10), new Point2D(0, 10),
            });
            var triangle = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(5, 3) });
            foreach (var shape in new[] { Rect(10, 2.6), u, triangle })
                AssertFullyCovered(shape, 0.5, 0.01, OffsetPolyLinesCalculator.Hatch(new[] { shape }, 0.5, angle).Passes);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(2, 45)]
        [InlineData(3, 17)]
        public void Hatch_SeveralContours_CoversRectangleUAndTriangle(int contourPasses, double angle)
        {
            var u = new Polygon(new[]
            {
                new Point2D(0, 0), new Point2D(12, 0), new Point2D(12, 10), new Point2D(9.4, 10), new Point2D(9.4, 2.6),
                new Point2D(2.6, 2.6), new Point2D(2.6, 10), new Point2D(0, 10),
            });
            var triangle = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(5, 3) });
            foreach (var shape in new[] { Rect(10, 2.6), Rect(10, 10), u, triangle })
                // Tolerance for the diamonds in corners between two contour paths.
                AssertFullyCovered(shape, 0.5, 0.05, OffsetPolyLinesCalculator.Hatch(new[] { shape }, 0.5, angle, contourPasses: contourPasses).Passes);
        }

        [Fact]
        public void Hatch_FinishesOneLegOfAUBeforeTheOther()
        {
            // U with two legs: every row in the legs has one piece on the left and one on the right. The hatch should
            // first complete one leg, then the other, instead of jumping back and forth in every row.
            var u = new Polygon(new[]
            {
                new Point2D(0, 0), new Point2D(12, 0), new Point2D(12, 10), new Point2D(9.4, 10), new Point2D(9.4, 2.6),
                new Point2D(2.6, 2.6), new Point2D(2.6, 10), new Point2D(0, 10),
            });

            var passes = OffsetPolyLinesCalculator.Hatch(new[] { u }, 0.5, 0).Passes;

            var lines = passes.Where(p => p.Points.Count == 2 && Math.Abs(p.Points[0].Y - p.Points[1].Y) < 1e-9).ToList();
            int jumps = lines.Zip(lines.Skip(1), (a, b) => Distance(a.Points[^1], b.Points[0])).Count(d => d > 1.0);
            Assert.InRange(jumps, 1, 3);
        }

        [Fact]
        public void Hatch_RunsTheContourPassesThenHatchesTheRest()
        {
            var passes = OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 10) }, 0.5, 0, contourPasses: 3).Passes;

            // Three closed contour paths half, one and a half and two and a half widths inside, then only hatch lines.
            var closed = passes.TakeWhile(p => p.Points[0] == p.Points[^1]).ToList();
            Assert.Equal(3, closed.Count);
            Assert.Equal(new[] { 0.25, 0.75, 1.25 }, closed.Select(r => Math.Round(r.Points.Min(p => p.X), 6)).OrderBy(x => x));
            var hatch = passes.Skip(3).ToList();
            Assert.NotEmpty(hatch);
            Assert.All(hatch, line =>
            {
                Assert.NotEqual(line.Points[0], line.Points[^1]);
                Assert.All(line.Points, p => Assert.InRange(p.X, 1.25 - 1e-6, 8.75 + 1e-6));
            });
        }

        [Fact]
        public void Hatch_FinishesOneIslandBeforeTheNext()
        {
            var near = Rect(4, 4);
            var far = new Polygon(near.Points.Select(p => new Point2D(p.X + 20, p.Y)).ToList());
            var fills = new Func<IReadOnlyList<Polygon>, ToolpathSet>[]
            {
                a => OffsetPolyLinesCalculator.Hatch(a, 0.5, 0),
                a => OffsetPolyLinesCalculator.Hatch(a, 0.5, 0, contourPasses: 2),
            };
            foreach (var fill in fills)
            {
                // Order of the areas: which area each path works on may change only once.
                var islandOfPass = fill(new[] { far, near }).Passes.Select(p => p.Points[0].X > 10).ToList();
                int switches = islandOfPass.Zip(islandOfPass.Skip(1), (a, b) => a != b).Count(s => s);
                Assert.Equal(1, switches);
                Assert.False(islandOfPass[0], "The area closer to the origin first.");
            }
        }
        [Fact]
        public void Hatch_LinesStayAHalfWidthInside()
        {
            var area = Rect(10, 6);

            var passes = OffsetPolyLinesCalculator.Hatch(new[] { area }, 0.5, 30).Passes;

            // Centre of every path at most up to the contour of the first path: so the line edge ends on the outer contour.
            Assert.All(passes.SelectMany(p => p.Points), p =>
            {
                Assert.InRange(p.X, 0.25 - 1e-6, 9.75 + 1e-6);
                Assert.InRange(p.Y, 0.25 - 1e-6, 5.75 + 1e-6);
            });
        }

        [Fact]
        public void Hatch_SpacingBelowLineWidth_OverlapsLines()
        {
            int full = OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 10) }, 0.5, 0, 1.0).Passes.Count;
            int dense = OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 10) }, 0.5, 0, 0.5).Passes.Count;

            Assert.True(dense > full * 1.8, $"{dense} gegen {full}");
        }

        [Fact]
        public void Hatch_SpacingAboveLineWidth_LeavesGaps()
        {
            var rows = OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 10) }, 0.5, 0, 3).Passes.Skip(1).Select(p => p.Points[0].Y).OrderBy(y => y).ToList();

            Assert.True(rows.Count > 3);
            Assert.All(rows.Zip(rows.Skip(1)), r => Assert.Equal(1.5, r.Second - r.First, 6));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Hatch(new[] { Rect(10, 10) }, 0.5, 0, 0));
        }

        [Theory]
        [InlineData(StepKind.Copper)]
        [InlineData(StepKind.SolderMask)]
        [InlineData(StepKind.Silk)]
        public void LaserSteps_TakeTheSpotWidthFromTheMachine_AndAllowWideSpacing(StepKind kind)
        {
            var plan = Plan(s => { s.Copper.HatchRest = true; s.Copper.HatchSpacing = s.Mask.HatchSpacing = s.Silk.HatchSpacing = 250; });

            Assert.Equal(0.075, Output(plan, kind, BoardSide.Top).LineWidth);
            var wide = Output(plan, kind, BoardSide.Top, MachineProfile.Default with { LaserSpotWidth = 0.15 });
            Assert.Equal(0.15, wide.LineWidth);
            Assert.NotEmpty(wide.Paths);
            Assert.Contains("laser spot", Assert.Throws<InvalidOperationException>(() => Output(plan, kind, BoardSide.Top, MachineProfile.Default with { LaserSpotWidth = 0 })).Message);
        }

        [Fact]
        public void HatchAngle_AndPowerMode_ComeFromTheMachine()
        {
            var plan = Plan(s => { s.Copper.HatchRest = true; s.Mask.Mode = MaskMode.ScrapeOpenings; });
            var a350 = MachineProfile.SnapmakerA350T;
            var turned = a350 with { HatchAngle = 30 };
            // Silkscreen is missing here: its lines are so narrow that nothing is left to hatch.
            foreach (var kind in new[] { StepKind.Copper, StepKind.SolderMask })
            {
                double[] Angles(MachineProfile p) => Output(plan, kind, BoardSide.Top, p).Paths.Where(l => l.Points.Count == 2)
                    .Select(l => Math.Round(Math.Atan2(l.Points[1].Y - l.Points[0].Y, l.Points[1].X - l.Points[0].X) * 180 / Math.PI + 180, 2) % 180).Distinct().ToArray();
                Assert.Contains(0.0, Angles(a350));
                Assert.Contains(30.0, Angles(turned));
                Assert.DoesNotContain(30.0, Angles(a350));
            }

            bool Constant(StepKind kind, MachineProfile p) => Output(plan, kind, BoardSide.Top, p).BuildGCode(p).Lines.Contains("M3 S0");
            Assert.Equal((false, true), (Constant(StepKind.Copper, a350), Constant(StepKind.PasteStencil, a350)));
            var swapped = a350 with { EngraveConstantPower = true, CutConstantPower = false };
            Assert.Equal((true, false), (Constant(StepKind.Copper, swapped), Constant(StepKind.PasteStencil, swapped)));
        }

        [Fact]
        public void Hatch_AcuteTriangle_HasNoGapsInCorners()
        {
            var triangle = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(5, 3) });

            AssertFullyCovered(triangle, 0.5, 0.05);
        }

        [Fact]
        public void Fill_Square_HasNoGapsBetweenRingsAtCorners()
        {
            // In the corners, concentric paths are 1.4 line widths apart on the bisector.
            AssertFullyCovered(Rect(10, 10), 1.0, 0.05);
        }

        [Fact]
        public void Drill_HolesAreNotMirrored()
        {
            var drills = Output(Plan(), StepKind.Drill);

            Assert.Equal(4, drills.Holes.Count);
            foreach (var pad in Pads)
                Assert.Contains(drills.Holes, h => Distance(h.Center, Top(pad)) < 0.01);
            Assert.Equal("4 holes (4 × 0.8 mm)", drills.Summary);
        }

        [Fact]
        public void Drill_OneStepPerBit_SmallestFirst_EveryHoleOnce()
        {
            var source = FullBoard.Value;
            // 0.8001 mm is an imperial size and needs the same drill bit as 0.8 mm.
            var drills = new[] { new Drill(new Point2D(5, 5), 3.2), new Drill(new Point2D(6, 5), 0.8), new Drill(new Point2D(7, 5), 0.8001), new Drill(new Point2D(8, 5), 1.0) };
            var board = new BoardData("bits", new System.Collections.Generic.Dictionary<(LayerKind, BoardSide), System.Collections.Generic.IReadOnlyList<Polygon>>(), drills, source.Outline);
            var settings = new ProcessSettings();
            ProcessPlan.ChooseBlank(board, settings, Pins);
            var plan = ProcessPlan.Create(board, settings, Pins);

            var steps = plan.Steps.Where(s => s.Kind == StepKind.Drill).ToList();
            Assert.Equal(new[] { "Drill 0.8 mm", "Drill 1.0 mm", "Drill 3.2 mm" }, steps.Select(s => s.Title));
            Assert.Equal(new[] { "01_Drill_0.8mm", "02_Drill_1.0mm", "03_Drill_3.2mm" }, steps.Select(s => s.FileStem));
            Assert.Equal(3, steps.Select(s => s.Key).Distinct().Count());
            Assert.Equal(new[] { 2, 1, 1 }, steps.Select(s => StepPlanner.Plan(plan, s, MachineProfile.Default).Holes.Count));
        }

        [Fact]
        public void Outline_CutsOutsideTheBoardByToolRadius()
        {
            var output = Output(Plan(s => s.Outline.ToolDiameter = 1.0), StepKind.Outline);
            var points = output.Paths.SelectMany(p => p.Points).ToList();

            Assert.Equal(164.5, points.Min(p => p.X), 2);
            Assert.Equal(185.5, points.Max(p => p.X), 2);
            Assert.Equal(167, points.Min(p => p.Y), 2);
            Assert.Equal(183, points.Max(p => p.Y), 2);
        }

        [Fact]
        public void Outline_MillsInPassesDownToBelowMaterial()
        {
            var output = Output(Plan(s => { s.Job.MaterialHeight = 1.6; s.Outline.DepthPerPass = 0.4; s.Outline.ExtraDepth = 0.2; }), StepKind.Outline);
            var machine = new SimulatedMachine();

            var file = output.BuildGCode(MachineProfile.Default);
            MillJob.Run(machine, output.Paths, new MillSettings { MaterialHeight = 1.6, DepthPerPass = 0.4, ExtraDepth = 0.2 });

            var cutDepths = machine.Moves.Where(m => m.SpindleOn && !m.Rapid && m.From != m.To).Select(m => Math.Round(m.Z, 3)).Distinct().ToList();
            Assert.Equal(new[] { 1.2, 0.8, 0.4, 0.0, -0.2 }, cutDepths);
            Assert.Contains(file.Lines, l => l.StartsWith("M106 S255", StringComparison.Ordinal));
        }

        [Fact]
        public void Outline_HasTabsOnOuterContour()
        {
            var output = Output(Plan(s => { s.Outline.TabCount = 4; s.Outline.TabWidth = 1.5; }), StepKind.Outline);

            Assert.Equal(4, output.Tabs.Count);
            foreach (var tab in output.Tabs)
            {
                double length = 0;
                for (int i = 1; i < tab.Points.Count; i++) length += Distance(tab.Points[i - 1], tab.Points[i]);
                Assert.Equal(1.5, length, 3);
            }
        }

        [Fact]
        public void Outline_WithoutTabs_HasNone()
        {
            Assert.Empty(Output(Plan(s => s.Outline.TabCount = 0), StepKind.Outline).Tabs);
        }

        [Fact]
        public void Mill_RaisesToTabHeightOverTabs_InDeepPasses()
        {
            var square = new Polyline(new[] { new Point2D(0, 0), new Point2D(40, 0), new Point2D(40, 40), new Point2D(0, 40), new Point2D(0, 0) });
            var settings = new MillSettings { MaterialHeight = 1.6, DepthPerPass = 0.4, ExtraDepth = 0.2, TabLength = 2.5, TabHeight = 0.5 };
            var machine = new SimulatedMachine();

            // Tab centres at 20, 60, 100, 140 mm along the path: the middle of a side each.
            MillJob.Run(machine, new[] { square }, settings, new[] { (IReadOnlyList<double>)new[] { 20.0, 60, 100, 140 } });

            var cuts = machine.Moves.Where(m => m.SpindleOn && !m.Rapid && m.From != m.To).ToList();
            var tabMids = new[] { new Point2D(20, 0), new Point2D(40, 20), new Point2D(20, 40), new Point2D(0, 20) };
            bool OverTab(SimulatedMove m)
            {
                var mid = new Point2D((m.From.X + m.To.X) / 2, (m.From.Y + m.To.Y) / 2);
                return tabMids.Any(t => Distance(t, mid) < 1.25);
            }
            // Above a tab nothing is ever milled below the tab height ...
            Assert.DoesNotContain(cuts, m => m.Z < 0.5 - 1e-9 && OverTab(m));
            // ... but at tab height, in every deep pass (0.4 / 0.0 / -0.2) above all four tabs.
            Assert.Equal(3 * 4, cuts.Count(m => Math.Abs(m.Z - 0.5) < 1e-9 && OverTab(m)));
            // The contour itself is milled to below the material.
            Assert.Contains(cuts, m => Math.Abs(m.Z + 0.2) < 1e-9);
        }

        [Fact]
        public void Plan_ContainsAllSteps_EvenWithOldCheckmarks()
        {
            var plan = Plan(s => { s.EnabledSteps["Outline_Both"] = true; s.EnabledSteps["Silk_Top"] = false; });

            Assert.Equal(Plan().Steps.Select(s => s.Key), plan.Steps.Select(s => s.Key));
            Assert.False(plan.Settings.Clone().EnabledSteps["Silk_Top"]);
        }

        [Fact]
        public void Blank_ChosenByUser_IsKeptWhileBoardFits()
        {
            var settings = new ProcessSettings();
            settings.Job.Blank = new Blank(160, 100).Name;

            Assert.True(ProcessPlan.KeepOrChooseBlank(FullBoard.Value, settings, Pins));
            Assert.Equal("160 × 100", settings.Job.Blank);

            settings.Job.Blank = "does not exist";
            Assert.True(ProcessPlan.KeepOrChooseBlank(FullBoard.Value, settings, Pins));
            Assert.Equal("80 × 100", settings.Job.Blank);
        }

        [Fact]
        public void Laser_PowerPercentScalesProfilePower()
        {
            var output = Output(Plan(s => s.Silk.Power = 10), StepKind.Silk, BoardSide.Top);

            var lines = output.BuildGCode(MachineProfile.Default).Lines;

            Assert.Contains("M106 S26 ;Laser ON", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("M106 S255", StringComparison.Ordinal));
        }

        // ---------- Settings ----------

        [Fact]
        public void Settings_RoundTripThroughJson()
        {
            var settings = new ProcessSettings();
            settings.Copper.Mode = CopperMode.ClearAll;
            settings.Job.Blank = "80 × 100";
            settings.Job.Rotate = true;
            settings.Mask.OpeningGrow = 0.12;

            var copy = ProcessSettings.FromJson(settings.ToJson());

            Assert.Equal(CopperMode.ClearAll, copy.Copper.Mode);
            Assert.Equal("80 × 100", copy.Job.Blank);
            Assert.True(copy.Job.Rotate);
            Assert.Equal(0.12, copy.Mask.OpeningGrow);
            Assert.Equal(8, copy.TableHoles.DrillDepth);
            Assert.Contains("\"ClearAll\"", settings.ToJson());
        }

        [Fact]
        public void Settings_BrokenFileGivesDefaults()
        {
            using (var temp = new TestData.TempDirectory())
            {
                var path = Path.Combine(temp.Path, "process.json");
                File.WriteAllText(path, "{ kaputt");

                var settings = ProcessSettings.LoadOrDefault(path);

                Assert.Equal(new CopperSettings().Feed, settings.Copper.Feed);
            }
        }
    }
}
