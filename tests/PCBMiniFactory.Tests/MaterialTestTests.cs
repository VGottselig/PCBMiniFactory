using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using System;
using System.Globalization;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class MaterialTestTests
    {
        private static readonly MachineProfile Snapmaker = MachineProfile.SnapmakerA350T;

        [Fact]
        public void Engrave_IsSpeedByPowerMatrix_WithFilledSquares()
        {
            var s = new LaserMaterialTestSettings { SpeedCount = 3, SpeedMin = 600, SpeedMax = 1800, PowerCount = 4, PowerMin = 25, PowerMax = 100, CellSize = 5, Gap = 2, FillInterval = 0.5, Labels = false };

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            Assert.Equal(12, plan.Cells.Count);
            Assert.Equal(new[] { 600, 1200, 1800 }, plan.Cells.Select(c => c.Feed).Distinct().ToArray());
            Assert.Equal(new[] { 25.0, 50, 75, 100 }, plan.Cells.Select(c => c.Power).Distinct().ToArray());
            // Oben links der kleinste Vorschub mit der kleinsten Leistung.
            var first = plan.Cells.Single(c => c.Row == 0 && c.Column == 0);
            Assert.Equal(plan.Cells.Max(c => c.Bounds.MaxY), first.Bounds.MaxY);
            Assert.Equal(plan.Cells.Min(c => c.Bounds.MinX), first.Bounds.MinX);
            // Gefüllt: 5 mm / 0,5 mm = 10 Linien je Feld.
            Assert.All(plan.Outputs, o => Assert.Equal(10, o.Paths.Count));
            Assert.Equal(12, plan.Outputs.Count);
        }

        [Theory]
        [InlineData(MaterialTestKind.Engrave, SvgOrigin.BottomLeft)]
        [InlineData(MaterialTestKind.Engrave, SvgOrigin.Center)]
        [InlineData(MaterialTestKind.Cut, SvgOrigin.BottomLeft)]
        public void InTheDrawing_RunsExactlyWhereItLies_WithTheMaterialOfTheDrawing(MaterialTestKind kind, SvgOrigin origin)
        {
            // Eigene Lage und Stärke des Tests zählen in der Zeichnung nicht; ein Teil der Felder ist abgeschaltet.
            var s = new LaserMaterialTestSettings { Kind = kind, OffsetX = 77, OffsetY = 88, MaterialHeight = 9, EnergyMin = 30, FillInterval = 0.5 };
            var (drawing, objects) = LaserMaterialTest.ToDrawing(s, Snapmaker);
            var placed = SvgPlanner.Place(drawing, new SvgPlacementSettings { Origin = origin, OffsetX = 120, OffsetY = 40 });

            // Ein gewöhnlicher Laserschritt, in dem jedes Feld ein Objekt mit eigenen Werten ist.
            var settings = new SvgSettings();
            (settings.Placement.MaterialHeight, settings.Placement.Material) = (3, "Holz");
            var step = SvgStep.Create(SvgOperation.Laser);
            SvgObjects.Store(step, objects);
            var outputs = SvgPlanner.Plan(placed, step.Clone(), settings, Snapmaker, source: drawing);

            var plan = LaserMaterialTest.Plan(s, Snapmaker);
            var squares = placed.Paths.Where(p => p.Color == LaserMaterialTest.CellColor).Select(p => Core.Bounds2D.Of(p.Subpaths[0].Points)).ToList();
            var cells = plan.Cells.Where(c => c.Enabled).ToList();
            Assert.True(cells.Count < plan.Cells.Count);
            Assert.Equal(cells.Count, squares.Count);
            Assert.Equal(1 + cells.Count, outputs.Sum(o => o.Objects.Count));
            var label = (ISvgLaserSection)outputs[0].Settings;
            Assert.Equal((SvgLaserWork.Engrave, s.LabelFeed, s.LabelPower), (label.Work, label.Feed, label.Power));
            for (int i = 0; i < cells.Count; i++)
            {
                var output = outputs.Single(o => o.Objects.Contains(i + 1));
                var values = (ISvgLaserSection)output.Settings;
                Assert.Equal((kind == MaterialTestKind.Cut ? SvgLaserWork.Cut : SvgLaserWork.Engrave, cells[i].Feed, cells[i].Power, cells[i].Passes), (values.Work, values.Feed, values.Power, values.Passes));
                // Gefahren wird im Feld, wo es in der Zeichnung liegt.
                Assert.Contains(output.Output.Paths.SelectMany(p => p.Points), p => p.X >= squares[i].MinX - 1e-6 && p.X <= squares[i].MaxX + 1e-6 && p.Y >= squares[i].MinY - 1e-6 && p.Y <= squares[i].MaxY + 1e-6);
            }
            if (kind != MaterialTestKind.Cut) return;
            // Der Fokus wandert durch die Materialstärke der Zeichnung, auch wenn sie erst nach dem Platzieren gemessen wird.
            settings.Placement.MaterialHeight = 1;
            var deepest = SvgPlanner.Plan(placed, step, settings, Snapmaker with { LaserFocusHeight = 20 }, source: drawing).Last(o => ((ISvgLaserSection)o.Settings).Passes == 5);
            Assert.Equal(new[] { 21.0, 20.8, 20.6, 20.4, 20.2 }, deepest.Output.Simulate(Snapmaker with { LaserFocusHeight = 20 }).Where(m => m.LaserOn).Select(m => Math.Round(m.Z, 3)).Distinct());
        }

        [Fact]
        public void Focus_EveryLineAtItsOwnHeight_AlsoAsObjectsAndWhenStartedFromTheApp()
        {
            var s = new LaserMaterialTestSettings { Kind = MaterialTestKind.Focus, FocusMin = -1, FocusMax = 1.5, FocusStep = 0.5, LineSpacing = 1, LineLength = 20, MaterialHeight = 3, LinePower = 35 };
            var heights = new[] { 1.5, 1, 0.5, 0, -0.5, -1 };

            var plan = LaserMaterialTest.Plan(s, Snapmaker with { LaserFocusHeight = 40 });
            Assert.Equal(heights, plan.Cells.Select(c => c.FocusOffset));
            // Oben die höchste Stellung, je 1 mm Abstand.
            Assert.All(plan.Cells.Zip(plan.Cells.Skip(1)), p => Assert.Equal(1, p.First.Bounds.MinY - p.Second.Bounds.MinY, 6));
            Assert.Equal((0.0, 0.0), (Math.Round(plan.Bounds.MinX, 6), Math.Round(plan.Bounds.MinY, 6)));

            var (drawing, objects) = LaserMaterialTest.ToDrawing(s, Snapmaker with { LaserFocusHeight = 40 });
            var settings = new SvgSettings();
            settings.Placement.MaterialHeight = 3;
            var step = SvgStep.Create(SvgOperation.Laser);
            SvgObjects.Store(step, objects);
            double[] Heights(MachineProfile profile)
            {
                var outputs = SvgPlanner.Plan(SvgPlanner.Place(drawing, settings.Placement), step, settings, profile, source: drawing);
                // Das erste ist die Beschriftung, sie liegt im Fokus.
                Assert.Equal(1 + heights.Length, outputs.Count);
                return outputs.Select(o => Assert.Single(o.Output.Simulate(profile).Where(m => m.LaserOn).Select(m => Math.Round(m.Z, 3)).Distinct())).ToArray();
            }
            Assert.Equal(heights.Prepend(0).Select(h => 43 + h), Heights(Snapmaker with { LaserFocusHeight = 40 }));

            // Aus der App gestartet steht der Kopf schon im Fokus; Z zählt ab dort, und jeder Teil endet wieder bei 0.
            var direct = Snapmaker.ForDirectStart(3);
            Assert.Equal(heights.Prepend(0), Heights(direct));
            var file = StepOutput.BuildGCode(SvgPlanner.Plan(drawing, step, settings, direct).Select(o => o.Output).ToList(), direct);
            Assert.Equal((-1.0, 1.5), (file.Statistics.MinZ, file.Statistics.MaxZ));
            var z = file.Lines.Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^G[01] .*Z")).ToList();
            Assert.EndsWith("Z0", z.Last().Split(' ').Single(w => w.StartsWith("Z")));
        }

        [Fact]
        public void Focus_TakesFeedAndPowerFromTheMaterial_AndFollowsItLater()
        {
            var profile = Snapmaker with { LaserFocusHeight = 40 };
            var settings = new SvgSettings();
            var material = settings.Materials.First();
            settings.Placement.Material = material.Name;
            (material.EngraveFeed, material.EngravePower) = (1234, 56);
            var test = new LaserMaterialTestSettings { Kind = MaterialTestKind.Focus, LineFeed = 900, LinePower = 20, LabelFeed = 800, LabelPower = 10 };

            var (drawing, objects) = LaserMaterialTest.ToDrawing(test, profile, material);
            var step = SvgStep.Create(SvgOperation.Laser);
            SvgObjects.Store(step, objects);
            var values = SvgPlanner.Plan(drawing, step, settings, profile).Select(o => (ISvgLaserSection)o.Settings).ToList();
            Assert.Equal(25, values.Select(v => v.FocusOffset).Distinct().Count());
            Assert.All(values, v => Assert.Equal((1234, 56.0), (v.Feed, v.Power)));
            Assert.Equal((900, 20.0), (test.LineFeed, test.LinePower));

            material.EngravePower = 30;
            Assert.All(SvgPlanner.Plan(drawing, step, settings, profile), o => Assert.Equal(30, ((ISvgLaserSection)o.Settings).Power));

            // Ohne Material die eingetragenen Werte.
            var own = LaserMaterialTest.ToDrawing(test, profile).Objects;
            Assert.Equal((800, 10.0, 900, 20.0), (own[0].Lines.Feed, own[0].Lines.Power, own[1].Lines.Feed, own[1].Lines.Power));
        }

        [Fact]
        public void Focus_ZeroHasALine_AndUnsafeOrUselessSettingsAreRefused()
        {
            var profile = Snapmaker with { LaserFocusHeight = 40 };
            LaserMaterialTestSettings S(double min, double max, double step) => new LaserMaterialTestSettings { Kind = MaterialTestKind.Focus, FocusMin = min, FocusMax = max, FocusStep = step };

            Assert.Equal(new[] { 0.9, 0.6, 0.3, 0, -0.3, -0.6, -0.9 }, LaserMaterialTest.Plan(S(-1, 1, 0.3), profile).Cells.Select(c => c.FocusOffset));
            Assert.Equal(25, LaserMaterialTest.Plan(new LaserMaterialTestStore { Kind = MaterialTestKind.Focus }.Active, profile).Cells.Count);
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(S(-6, 1, 0.5), profile));
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(S(1, 1, 0.5), profile));
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(S(-1, 1, 0), profile));
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(S(-1, 1, 0.5), profile with { LaserFocusHeight = null, SnapmakerUrl = "" }));
        }

        [Fact]
        public void Engrave_GCode_HasOwnFeedAndPowerPerCell()
        {
            var s = new LaserMaterialTestSettings { SpeedCount = 2, SpeedMin = 600, SpeedMax = 1200, PowerCount = 2, PowerMin = 50, PowerMax = 100, CellSize = 2, FillInterval = 1, Labels = false };

            var lines = LaserMaterialTest.Plan(s, Snapmaker).BuildGCode(Snapmaker).Lines;

            // Snapmaker: Leistung an den Fahrbefehlen, 255 = 100 %.
            Assert.Contains(lines, l => l.StartsWith("G1 ") && l.EndsWith(" S128"));
            Assert.Contains(lines, l => l.StartsWith("G1 ") && l.EndsWith(" S255"));
            Assert.Contains("G1 F600", lines);
            Assert.Contains("G1 F1200", lines);
            Assert.Equal("bottom-left", lines.Single(l => l.StartsWith(";origin:")).Substring(9));
            Assert.Contains("M4 S0", lines);
        }

        [Fact]
        public void Cut_IsSpeedByPassesMatrix_FullPower_OutlinesOnly()
        {
            var s = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedCount = 2, SpeedMin = 100, SpeedMax = 300, PassesMin = 1, PassesMax = 3, CellSize = 10, Labels = false };

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            Assert.Equal(6, plan.Cells.Count);
            Assert.All(plan.Cells, c => Assert.Equal(100, c.Power));
            Assert.Equal(new[] { 1, 2, 3 }, plan.Cells.Select(c => c.Passes).Distinct().ToArray());
            // Je Durchgang ein geschlossener Umriss, keine Füllung.
            for (int i = 0; i < plan.Cells.Count; i++)
            {
                Assert.Equal(plan.Cells[i].Passes, plan.Outputs[i].Paths.Count);
                Assert.All(plan.Outputs[i].Paths, p => Assert.Equal(5, p.Points.Count));
            }
            var lines = plan.BuildGCode(Snapmaker).Lines;
            Assert.Contains("M3 S0", lines);
            Assert.DoesNotContain("M4 S0", lines);
            // Wie Luban steht S nur am ersten Schnitt nach jeder Leerfahrt; jede gesetzte Leistung ist 100 %.
            var powered = lines.Where(l => l.StartsWith("G1 X") && l.Contains(" S")).ToList();
            Assert.NotEmpty(powered);
            Assert.All(powered, l => Assert.EndsWith(" S255", l));
        }

        [Fact]
        public void Labels_AreEngravedFirst_WithTheirOwnPower()
        {
            var s = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedCount = 2, SpeedMin = 100, SpeedMax = 300, PassesMin = 1, PassesMax = 2, Labels = true, LabelPower = 40, LabelFeed = 1500 };

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            Assert.Equal(plan.Cells.Count + 1, plan.Outputs.Count);
            Assert.NotEmpty(plan.Labels);
            var lines = plan.BuildGCode(Snapmaker).Lines.ToList();
            int firstLabel = lines.FindIndex(l => l.StartsWith("G1 X") && l.EndsWith(" S102"));   // 40 % von 255
            int firstCut = lines.FindIndex(l => l.StartsWith("G1 X") && l.EndsWith(" S255"));
            Assert.True(firstLabel >= 0 && firstLabel < firstCut);
            // Der Test beginnt genau an der eingestellten Lage (hier 0/0).
            Assert.Equal(0, plan.Bounds.MinX, 6);
            Assert.Equal(0, plan.Bounds.MinY, 6);
            // Ziffern liegen links und oberhalb der Felder, nicht darin.
            var cells = plan.Cells.Select(c => c.Bounds).ToList();
            Assert.All(plan.Labels.SelectMany(l => l.Points), p => Assert.DoesNotContain(cells, b => p.X > b.MinX + 1e-6 && p.X < b.MaxX - 1e-6 && p.Y > b.MinY + 1e-6 && p.Y < b.MaxY - 1e-6));
        }

        [Theory]
        [InlineData("1500")]
        [InlineData("12.5")]
        public void StrokeDigits_FitTheirWidth(string text)
        {
            var lines = StrokeDigits.Render(text, 10, 20, 3);
            double width = StrokeDigits.Width(text, 3);
            Assert.NotEmpty(lines);
            Assert.All(lines.SelectMany(l => l.Points), p =>
            {
                Assert.InRange(p.X, 10 - 1e-9, 10 + width + 1e-9);
                Assert.InRange(p.Y, 20 - 1e-9, 23 + 1e-9);
            });
        }

        [Fact]
        public void InvalidSettings_GiveClearMessages()
        {
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(new LaserMaterialTestSettings { SpeedCount = 0 }, Snapmaker));
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(new LaserMaterialTestSettings { PowerMin = 80, PowerMax = 20 }, Snapmaker));
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, PassesMin = 3, PassesMax = 2 }, Snapmaker));
        }

        [Fact]
        public void PowerSteps_AreWholeNumbers()
        {
            var s = new LaserMaterialTestSettings { SpeedCount = 1, PowerCount = 4, PowerMin = 20, PowerMax = 100, Labels = false };

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            Assert.Equal(new[] { 20.0, 47, 73, 100 }, plan.Cells.Select(c => c.Power).ToArray());
        }

        [Fact]
        public void EnergyBand_DropsTheExtremeCorners()
        {
            var s = new LaserMaterialTestSettings { SpeedCount = 5, SpeedMin = 600, SpeedMax = 3000, PowerCount = 5, PowerMin = 20, PowerMax = 100, Labels = false, EnergyMin = 15, EnergyMax = 85 };

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            // Schwächstes Feld: wenig Leistung, schnell. Stärkstes: volle Leistung, langsam.
            var weakest = plan.Cells.Single(c => c.Feed == 3000 && c.Power == 20);
            var strongest = plan.Cells.Single(c => c.Feed == 600 && c.Power == 100);
            Assert.Equal(0, weakest.Energy, 6);
            Assert.Equal(100, strongest.Energy, 6);
            Assert.False(weakest.Enabled);
            Assert.False(strongest.Enabled);
            // Gleiche Energie je mm (Leistung ÷ Vorschub) liegt gleich im Band: 20 % bei 600 wie 100 % bei 3000.
            Assert.Equal(plan.Cells.Single(c => c.Feed == 600 && c.Power == 20).Energy, plan.Cells.Single(c => c.Feed == 3000 && c.Power == 100).Energy, 6);
            Assert.True(plan.Cells.Single(c => c.Feed == 600 && c.Power == 20).Enabled);
            Assert.Equal(plan.Cells.Count(c => c.Enabled), plan.Outputs.Count);
            Assert.True(plan.Outputs.Count < plan.Cells.Count);
        }

        [Fact]
        public void EnergyBand_SkipsLabelsOfEmptyRows_AndRejectsEmptyBand()
        {
            var s = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedCount = 3, SpeedMin = 100, SpeedMax = 400, PassesMin = 1, PassesMax = 3, Labels = true, EnergyMin = 0, EnergyMax = 100 };
            int allLabels = LaserMaterialTest.Plan(s, Snapmaker).Labels.Count;
            s.EnergyMax = 10;   // nur das schwächste Feld: 1 Durchgang bei 400

            var plan = LaserMaterialTest.Plan(s, Snapmaker);

            Assert.Single(plan.Cells, c => c.Enabled);
            Assert.True(plan.Labels.Count < allLabels);
            Assert.Throws<ArgumentException>(() => LaserMaterialTest.Plan(new LaserMaterialTestSettings { EnergyMin = 60, EnergyMax = 40 }, Snapmaker));
        }

        [Fact]
        public void Store_KeepsEngraveAndCutSeparately()
        {
            var store = new LaserMaterialTestStore { Kind = MaterialTestKind.Cut };
            store.Engrave.SpeedMin = 1111;
            store.Cut.SpeedMin = 222;
            store.Cut.PassesMax = 7;

            var loaded = LaserMaterialTestStore.FromJson(store.ToJson());

            Assert.Equal(MaterialTestKind.Cut, loaded.Kind);
            Assert.Same(loaded.Cut, loaded.Active);
            Assert.Equal(1111, loaded.Engrave.SpeedMin);
            Assert.Equal(222, loaded.Cut.SpeedMin);
            Assert.Equal(7, loaded.Cut.PassesMax);
            Assert.Equal(MaterialTestKind.Engrave, loaded.Engrave.Kind);
            Assert.Equal(MaterialTestKind.Cut, loaded.Cut.Kind);
        }

        [Fact]
        public void Store_TakesOverOldSingleFile_ForBothKinds()
        {
            var old = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedMin = 333, PowerMax = 80, PassesMax = 4, OffsetX = 5 };

            var store = LaserMaterialTestStore.FromJson(old.ToJson());

            Assert.Equal(MaterialTestKind.Cut, store.Kind);
            Assert.Equal(333, store.Engrave.SpeedMin);
            Assert.Equal(333, store.Cut.SpeedMin);
            Assert.Equal(80, store.Engrave.PowerMax);
            Assert.Equal(4, store.Cut.PassesMax);
            Assert.Equal(5, store.Engrave.OffsetX);
            Assert.Equal(MaterialTestKind.Engrave, store.Engrave.Kind);
        }

        [Fact]
        public void Settings_RoundTrip_KeepAllValues()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbmf-mt-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var s = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedCount = 7, PassesMax = 9, LabelHeight = 2.5, OffsetX = 12 };
                s.Save(path);
                var loaded = LaserMaterialTestSettings.LoadOrDefault(path);
                Assert.Equal(s.ToJson(), loaded.ToJson());
                Assert.Contains("\"Cut\"", System.IO.File.ReadAllText(path));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
