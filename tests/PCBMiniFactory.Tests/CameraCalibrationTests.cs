using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Kamerakalibrierung mit gelasertem Gitter, ohne Maschine.</summary>
    public class CameraCalibrationTests
    {
        private static readonly Bounds2D Bed = new(0, 0, 320, 350);

        private static BedMapping Mapping(double shift = 0) => new(
            new Point2D[] { new(363 + shift, 508), new(657, 501), new(665, 777), new(370, 782) },
            new Point2D[] { new(122, 228), new(222, 228), new(222, 128), new(122, 128) });

        /// <summary>Eine Linse, die nach rechts zunehmend danebenliegt, ähnlich wie gemessen.</summary>
        private static Point2D Bend(Point2D p)
        {
            double u = (p.X - 160) / 160, v = (p.Y - 175) / 160;
            return new Point2D(0.1 - 0.6 * u - 0.7 * u * u, -0.3 + 0.4 * v + 0.5 * u * v);
        }

        private static List<CrossMatch> Matches() =>
            CrossGrid.Centers(Bed).Select(c => new CrossMatch(c, new Point2D(c.X + Bend(c).X, c.Y + Bend(c).Y))).ToList();

        // ---- Auftrag

        [Fact]
        public void Job_SwitchesTheFanOffBeforeTheFirstCross_AndNeverOn()
        {
            var lines = CrossGrid.Build(MachineProfile.SnapmakerA350T, Bed, new Point2D(0, 0), new CrossGridSettings()).Lines.ToList();
            int off = lines.IndexOf("M1010 S4 P0");
            Assert.InRange(off, 0, lines.FindIndex(l => l.StartsWith("G1 X") || l.StartsWith("G0 X")));
            Assert.DoesNotContain("M1010 S4 P100", lines);
            // Papierwerte aus dem Materialtest: jeder Strich mit voller Leistung bei 2000 mm/min.
            Assert.Equal(144, lines.Count(l => l.StartsWith("G1") && l.EndsWith(" S255")));
            Assert.Contains("G1 F2000", lines);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(102.5, 123.5)]
        public void Job_LiesAtTheSamePlaceOnTheBed_WhateverTheOrigin(double x, double y)
        {
            var s = CrossGrid.Build(MachineProfile.SnapmakerA350T with { LaserOffset = new Point2D(3, 3) }, Bed, new Point2D(x, y), new CrossGridSettings()).Statistics;
            Assert.Equal((15.0, 305.0, 10.0, 340.0), (s.MinX + x, s.MaxX + x, s.MinY + y, s.MaxY + y));
        }

        [Fact]
        public void Job_UsesTheChosenValues()
        {
            var profile = MachineProfile.SnapmakerA350T;
            var lines = CrossGrid.Build(profile, Bed, default, new CrossGridSettings { Power = 40, Feed = 800, TravelFeed = 500, Fan = FanState.On }).Lines;
            Assert.Equal(144, lines.Count(l => l.StartsWith("G1") && l.EndsWith(" S102")));
            Assert.Contains("G1 F800", lines);
            Assert.Contains("G0 F500", lines);
            Assert.Contains("M1010 S4 P100", lines);
            Assert.True(lines.ToList().IndexOf("M1010 S4 P0") > lines.ToList().FindLastIndex(l => l.StartsWith("G1")));

            foreach (var bad in new[] { new CrossGridSettings { Power = 0 }, new CrossGridSettings { Power = 101 }, new CrossGridSettings { Feed = 0 }, new CrossGridSettings { TravelFeed = 60000 },
                new CrossGridSettings { PaperThickness = -0.1 }, new CrossGridSettings { PaperThickness = 20 }, new CrossGridSettings { PaperThickness = double.NaN } })
                Assert.Throws<ArgumentException>(() => CrossGrid.Build(profile, Bed, default, bad));
        }

        [Fact]
        public void Values_AreRemembered_AndBadOnesFallBack()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
            try
            {
                Assert.Equal((100, 2000), (CrossGridSettings.LoadOrDefault(path).Power, CrossGridSettings.LoadOrDefault(path).Feed));
                Assert.Equal(0.2, CrossGridSettings.LoadOrDefault(path).PaperThickness);
                new CrossGridSettings { Power = 70, Feed = 1500, TravelFeed = 900, PaperThickness = 0.3, Fan = FanState.On }.Save(path);
                var s = CrossGridSettings.LoadOrDefault(path);
                Assert.Equal((70, 1500, 900, 0.3, FanState.On), (s.Power, s.Feed, s.TravelFeed, s.PaperThickness, s.Fan));
                new CrossGridSettings { Power = 500 }.Save(path);
                Assert.Equal(100, CrossGridSettings.LoadOrDefault(path).Power);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ---- Kreuze finden

        /// <summary>Zeichnet das Gitter, wie es die Kamera sähe: dunkle Striche auf hellem Papier.</summary>
        private static byte[] Photo(Func<Point2D, bool> horizontal, Func<Point2D, bool> vertical)
        {
            const int w = 1024, h = 1280;
            var pixels = Enumerable.Repeat((byte)200, w * h * 4).ToArray();
            var map = Mapping();
            void Dot(double x, double y)
            {
                var bent = Bend(new Point2D(x, y));
                var p = map.ToPixel(new Point2D(x + bent.X, y + bent.Y));
                for (int dy = 0; dy <= 1; dy++)
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int px = (int)Math.Floor(p.X) + dx, py = (int)Math.Floor(p.Y) + dy;
                        double share = (1 - Math.Abs(p.X - px)) * (1 - Math.Abs(p.Y - py));
                        for (int c = 0; c < 3; c++) { int i = (py * w + px) * 4 + c; pixels[i] = (byte)Math.Min(pixels[i], 200 - 120 * share); }
                    }
            }
            foreach (var c in CrossGrid.Centers(Bed))
                for (double k = -5; k <= 5; k += 0.05)
                {
                    if (horizontal(c)) Dot(c.X + k, c.Y);
                    if (vertical(c)) Dot(c.X, c.Y + k);
                }
            return pixels;
        }

        [Fact]
        public void Find_LocatesTheCrosses_AndSkipsIncompleteOnes()
        {
            // Links kein Papier: gar nichts zu sehen. Ein Kreuz hat nur den senkrechten Strich.
            var found = CrossGrid.Find(Photo(c => c.X > 20 && c != new Point2D(260, 295), c => c.X > 20), 1024, 1280, Mapping(), Bed);

            Assert.Equal(62, found.Count);
            Assert.DoesNotContain(found, m => m.Bed.X == 20 || m.Bed == new Point2D(260, 295));
            Assert.All(found, m =>
            {
                Assert.InRange(m.Seen.X - m.Bed.X - Bend(m.Bed).X, -0.2, 0.2);
                Assert.InRange(m.Seen.Y - m.Bed.Y - Bend(m.Bed).Y, -0.2, 0.2);
            });
        }

        // ---- Korrektur

        [Fact]
        public void Correction_RemovesTheError_InBothDirections()
        {
            var plain = Mapping();
            var better = plain.With(BedCorrection.Fit(Matches(), plain));
            foreach (var p in new Point2D[] { new(30, 30), new(160, 175), new(300, 15), new(290, 330) })
            {
                var pixel = plain.ToPixel(new Point2D(p.X + Bend(p).X, p.Y + Bend(p).Y));
                Assert.InRange(better.ToBed(pixel).X - p.X, -0.01, 0.01);
                Assert.InRange(better.ToBed(pixel).Y - p.Y, -0.01, 0.01);
                Assert.InRange(better.ToPixel(p).X - pixel.X, -0.01, 0.01);
                Assert.InRange(better.ToPixel(p).Y - pixel.Y, -0.01, 0.01);
            }
        }

        [Fact]
        public void Correction_IgnoresAWrongCross_AndRefusesTooFew()
        {
            var m = Matches();
            m[10] = new CrossMatch(m[10].Bed, new Point2D(m[10].Bed.X + 5, m[10].Bed.Y - 4));
            var fit = BedCorrection.Fit(m, Mapping());
            Assert.Equal(m.Count - 1, fit.Crosses);
            Assert.InRange(fit.MeanError, 0, 0.01);

            Assert.Throws<InvalidOperationException>(() => BedCorrection.Fit(m.Take(20).ToList(), Mapping()));
            // Genug Kreuze, aber nur auf der vorderen Hälfte des Betts.
            Assert.Throws<InvalidOperationException>(() => BedCorrection.Fit(Matches().Where(c => c.Bed.Y < 150).ToList(), Mapping()));
        }

        [Fact]
        public void Correction_IsKept_AndExpiresWithANewDeviceCalibration()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
            try
            {
                BedCorrection.Fit(Matches(), Mapping()).Save(path);
                var loaded = BedCorrection.LoadOrNull(path);
                Assert.True(loaded.Fits(Mapping()));
                Assert.False(loaded.Fits(Mapping(shift: 1)));
                Assert.Equal(Bend(new Point2D(300, 15)).X, loaded.At(new Point2D(300, 15)).X, 3);
                File.WriteAllText(path, "{ kaputt");
                Assert.Null(BedCorrection.LoadOrNull(path));
            }
            finally
            {
                File.Delete(path);
            }
            Assert.Null(BedCorrection.LoadOrNull(path));
        }

        // ---- Auf das Ende warten

        private sealed class Script : IMachineConnection
        {
            private readonly Queue<MachineStatus> _steps;
            public Script(params MachineStatus[] steps) => _steps = new Queue<MachineStatus>(steps);
            public bool IsConnected => true;
            public Task<MachineInfo> ConnectAsync(CancellationToken cancel = default) => Task.FromResult(new MachineInfo("Test", null));
            public Task DisconnectAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
            public Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default)
            {
                var s = _steps.Count > 1 ? _steps.Dequeue() : _steps.Peek();
                return s == null ? throw new MachineConnectionException("weg") : Task.FromResult(s);
            }
        }

        private static MachineStatus At(MachineState state, int line = 0) => new(state, state.ToString()) { CurrentLine = line, TotalLines = 100 };

        [Fact]
        public async Task Wait_EndsOnlyWhenTheJobReallyFinished()
        {
            var fast = TimeSpan.FromMilliseconds(1);
            var cancel = TestContext.Current.CancellationToken;
            var idle = At(MachineState.Idle);
            // Zuerst noch „bereit“, zwischendurch Aussetzer und Pause.
            Assert.True(await LaserStart.WaitUntilDoneAsync(new Script(idle, idle, At(MachineState.Running, 40), null, At(MachineState.Paused, 60), At(MachineState.Running, 100), idle), null, fast, cancel));
            Assert.False(await LaserStart.WaitUntilDoneAsync(new Script(At(MachineState.Running, 40), idle), null, fast, cancel));
            Assert.False(await LaserStart.WaitUntilDoneAsync(new Script(idle), null, fast, cancel));
        }
    }
}