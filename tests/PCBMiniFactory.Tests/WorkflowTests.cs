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

        /// <summary>Pads und Bohrungen der Testplatine in Gerber-Koordinaten. Die Platine ist 20 × 15 mm, Mitte (10, 7,5).</summary>
        private static readonly Point2D[] Pads = { new(5, 5), new(15, 5), new(15, 10), new(5, 10) };

        /// <summary>Standard-Stifte: Mitte (175, 175), ein Paar mit 90 mm Abstand, 3 mm.</summary>
        private static readonly PinLayout Pins = PinLayout.From(MachineProfile.Default);

        /// <summary>Gerber-Koordinate der Oberseite auf der Maschine: Platinenmitte auf die Stiftmitte.</summary>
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

        private static StepOutput Output(ProcessPlan plan, StepKind kind, BoardSide side = BoardSide.Both)
        {
            var step = plan.Steps.Single(s => s.Kind == kind && (side == BoardSide.Both || s.Side == side));
            return StepPlanner.Plan(plan, step);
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

        // ---------- Schritte ----------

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
                (StepKind.Outline, BoardSide.Both),
            }, steps);
        }

        [Fact]
        public void Plan_PreparationAndOutlineAreOptional_BoardStepsAreNumbered()
        {
            var steps = Plan().Steps;

            Assert.All(steps.Where(s => s.IsPreparation), s => { Assert.False(s.Enabled); Assert.Equal(0, s.Number); });
            Assert.False(steps.Single(s => s.Kind == StepKind.Outline).Enabled);
            var board = steps.Where(s => !s.IsPreparation).ToList();
            Assert.Equal(Enumerable.Range(1, board.Count), board.Select(s => s.Number));
            Assert.Equal("01_Kupfer_oben", board[0].FileStem);
            Assert.Equal("00_Rohling_vorbohren", steps[1].FileStem);
        }

        // ---------- Stifte und Rohlinge ----------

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
            Assert.Equal(new[] { 90.0, 150.0 }, PinLayout.ParseNumbers("90; 150", "Stiftabstände"));
            Assert.Throws<FormatException>(() => PinLayout.ParseBlanks("160 mal 100"));
            Assert.Throws<FormatException>(() => PinLayout.ParseNumbers("90; -5", "Stiftabstände"));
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
            // Stifte bei ±45, Radius 1,5, Abstand 1: entlang der Achse 2 · 42,5 = 85 mm.
            Assert.Equal((158.0, 85.0), Pins.UsableSize(new Blank(160, 100)));
            Assert.Equal((48.0, 85.0), Pins.UsableSize(new Blank(50, 160)));
        }

        [Fact]
        public void Blank_ChoosesSmallestThatFits_AndRotatesIfNeeded()
        {
            Assert.Equal((new Blank(80, 100), false), Pins.BestFit(21, 16));
            // 30 breit und 120 lang passt nur gedreht, als 120 × 30 auf 160 × 100.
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
            Assert.Contains("passt nicht", plan.Placement.FitProblem);
        }

        // ---------- Lage ----------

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
                // Nach dem Wenden um die Stiftachse liegt ein Punkt der Oberseite dort, wo die Unterseite ihn erwartet.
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

            // Rechte Kante der Platine (x = 20) zeigt nach dem Drehen nach oben.
            Assert.Equal(185, placement.Map(new Point2D(20, 7.5), BoardSide.Top).Y, 9);
            Assert.Equal(175, placement.Map(new Point2D(20, 7.5), BoardSide.Top).X, 9);
            Assert.Equal(15 + 1, placement.BoardWidth, 9);
            Assert.Equal(20 + 1, placement.BoardLength, 9);
        }

        [Fact]
        public void Placement_AllBoardStepsStayOnTheBlank_AndOffThePins()
        {
            var plan = Plan(s => s.Outline.ToolDiameter = 2);
            var blank = plan.Placement.BlankBounds;

            foreach (var step in plan.Steps.Where(s => !s.IsPreparation))
            {
                var output = StepPlanner.Plan(plan, step);
                var points = output.Paths.SelectMany(p => p.Points).Concat(output.Holes.Select(h => h.Center)).ToList();
                Assert.All(points, p =>
                {
                    Assert.InRange(p.X, blank.MinX, blank.MaxX);
                    Assert.InRange(p.Y, blank.MinY, blank.MaxY);
                    Assert.True(Pins.Pins.Min(pin => Distance(pin, p)) > 1.5 + 1, step + ": " + p);
                });
            }
        }

        // ---------- Vorbereitung ----------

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
            Assert.Equal("2 Löcher (2 × 3 mm)", output.Summary);
        }

        [Fact]
        public void BlankHoles_OnThePins_IsRejected()
        {
            var plan = Plan(s => s.BlankHoles.OffsetX = 0);
            var step = plan.Steps.Single(s => s.Kind == StepKind.BlankHoles);

            var ex = Assert.Throws<InvalidOperationException>(() => StepPlanner.Plan(plan, step));
            Assert.Contains("Passstift", ex.Message);
        }

        // ---------- Werkzeugwege ----------

        [Fact]
        public void Copper_Isolation_UsesEnoughShellsForIsolationWidth()
        {
            Assert.Equal(10, StepPlanner.ShellCount(0.5, 0.05));
            Assert.Equal(1, StepPlanner.ShellCount(0.01, 0.05));
            Assert.Equal(3, StepPlanner.ShellCount(0.25, 0.1));
        }

        [Fact]
        public void Copper_BottomIsMirrored()
        {
            var plan = Plan();
            var top = Output(plan, StepKind.Copper, BoardSide.Top);
            var bottom = Output(plan, StepKind.Copper, BoardSide.Bottom);

            Assert.NotEmpty(top.Paths);
            var s = plan.Settings.Copper;
            var unmirrored = OffsetPolyLinesCalculator.Negative(FullBoard.Value.Layer(LayerKind.Copper, BoardSide.Bottom),
                (float)s.LineWidth, StepPlanner.ShellCount(s.IsolationWidth, s.LineWidth)).Passes;
            // Gespiegelt an der Stiftachse x = 175.
            var expected = unmirrored.SelectMany(p => p.Points).Select(p => new Point2D(175 - (p.X - 10), p.Y - 7.5 + 175));
            var actual = bottom.Paths.SelectMany(p => p.Points).ToList();
            Assert.Equal(expected.Count(), actual.Count);
            Assert.All(expected.Zip(actual), e => Assert.True(Distance(e.First, e.Second) < 1e-9));
        }

        [Fact]
        public void Mask_AllButOpenings_KeepsPadsFree()
        {
            var plan = Plan(s => { s.Mask.LineWidth = 0.1; s.Mask.OpeningGrow = 0.05; });
            var output = Output(plan, StepKind.SolderMask, BoardSide.Top);

            Assert.NotEmpty(output.Paths);
            var points = output.Paths.SelectMany(p => p.Points).ToList();
            // Öffnung: Radius 1,0 + 0,05 Vergrößerung; die Bahnmitte liegt eine halbe Linienbreite weiter außen.
            Assert.All(points, p => Assert.True(Pads.Min(c => Distance(p, Top(c))) > 1.05 + 0.05 - 0.02));
            // Und die Bahnen bleiben innerhalb der Platine.
            Assert.All(points, p => Assert.InRange(p.X, 165, 185));
            Assert.All(points, p => Assert.InRange(p.Y, 167.5, 182.5));
        }

        [Fact]
        public void Mask_OpeningsOnly_ExposesOnlyPads()
        {
            var plan = Plan(s => { s.Mask.Mode = MaskMode.OpeningsOnly; s.Mask.LineWidth = 0.1; });
            var points = Output(plan, StepKind.SolderMask, BoardSide.Top).Paths.SelectMany(p => p.Points).ToList();

            Assert.NotEmpty(points);
            Assert.All(points, p => Assert.True(Pads.Min(c => Distance(p, Top(c))) < 1.1));
        }

        [Fact]
        public void Silk_ThinLines_AreFilled()
        {
            var output = Output(Plan(s => s.Silk.LineWidth = 0.05), StepKind.Silk, BoardSide.Top);

            Assert.NotEmpty(output.Paths);
            // Linie bei y = 12, Breite 0,2.
            Assert.All(output.Paths.SelectMany(p => p.Points), p => Assert.InRange(p.Y, 179.35, 179.65));
        }

        [Fact]
        public void Fill_PutsLineEdgeOnContour()
        {
            var square = new Polygon(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10), new Point2D(0, 10) });

            var passes = OffsetPolyLinesCalculator.Fill(new[] { square }, 1.0).Passes;

            Assert.Equal(5, passes.Count);
            var all = passes.SelectMany(p => p.Points).ToList();
            Assert.Equal(0.5, all.Min(p => p.X), 6);
            Assert.Equal(9.5, all.Max(p => p.X), 6);
        }

        [Fact]
        public void Drill_HolesAreNotMirrored()
        {
            var drills = Output(Plan(), StepKind.Drill);

            Assert.Equal(4, drills.Holes.Count);
            foreach (var pad in Pads)
                Assert.Contains(drills.Holes, h => Distance(h.Center, Top(pad)) < 0.01);
            Assert.Equal("4 Löcher (4 × 0,8 mm)", drills.Summary);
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
            var output = Output(Plan(s => { s.Outline.MaterialHeight = 1.6; s.Outline.DepthPerPass = 0.4; s.Outline.ExtraDepth = 0.2; }), StepKind.Outline);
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

            // Stegmitten bei 20, 60, 100, 140 mm Weglänge: jeweils Mitte einer Seite.
            MillJob.Run(machine, new[] { square }, settings, new[] { (IReadOnlyList<double>)new[] { 20.0, 60, 100, 140 } });

            var cuts = machine.Moves.Where(m => m.SpindleOn && !m.Rapid && m.From != m.To).ToList();
            var tabMids = new[] { new Point2D(20, 0), new Point2D(40, 20), new Point2D(20, 40), new Point2D(0, 20) };
            bool OverTab(SimulatedMove m)
            {
                var mid = new Point2D((m.From.X + m.To.X) / 2, (m.From.Y + m.To.Y) / 2);
                return tabMids.Any(t => Distance(t, mid) < 1.25);
            }
            // Unter der Steghöhe wird über einem Steg nie gefräst ...
            Assert.DoesNotContain(cuts, m => m.Z < 0.5 - 1e-9 && OverTab(m));
            // ... sondern auf Steghöhe, in jedem tiefen Durchgang (0,4 / 0,0 / -0,2) über allen vier Stegen.
            Assert.Equal(3 * 4, cuts.Count(m => Math.Abs(m.Z - 0.5) < 1e-9 && OverTab(m)));
            // Die Kontur selbst wird bis unter das Material gefräst.
            Assert.Contains(cuts, m => Math.Abs(m.Z + 0.2) < 1e-9);
        }

        [Fact]
        public void Plan_RemembersEnabledSteps()
        {
            var plan = Plan(s => { s.EnabledSteps["Outline_Both"] = true; s.EnabledSteps["Silk_Top"] = false; });

            Assert.True(plan.Steps.Single(s => s.Kind == StepKind.Outline).Enabled);
            Assert.False(plan.Steps.Single(s => s.Kind == StepKind.Silk).Enabled);
        }

        [Fact]
        public void Blank_ChosenByUser_IsKeptWhileBoardFits()
        {
            var settings = new ProcessSettings();
            settings.Job.Blank = new Blank(160, 100).Name;

            Assert.True(ProcessPlan.KeepOrChooseBlank(FullBoard.Value, settings, Pins));
            Assert.Equal("160 × 100", settings.Job.Blank);

            settings.Job.Blank = "gibt es nicht";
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

        // ---------- Einstellungen ----------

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

                Assert.Equal(new CopperSettings().LineWidth, settings.Copper.LineWidth);
            }
        }
    }
}
