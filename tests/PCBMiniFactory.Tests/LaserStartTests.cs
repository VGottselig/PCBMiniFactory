using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Start des Lasers aus der App: Reihenfolge, Höhe und wann nicht gestartet werden darf. Ohne Maschine.</summary>
    public class LaserStartTests
    {
        private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(1);
        private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(80);

        private sealed class FakeLaser : IMachineConnection, IJobControl, IFocusSource
        {
            public readonly List<string> Log = new();
            public MachineState State = MachineState.Idle;
            public bool? Homed = true;
            public double Z = 43, OffsetX = 100, OffsetY = 50;
            /// <summary>Gemeldete Höhen nach der Fahrt, der Reihe nach; danach die wirkliche.</summary>
            public readonly Queue<double> Reported = new();
            public bool Stuck;
            public Action AfterUpload;

            public bool IsConnected => true;
            public Task<MachineInfo> ConnectAsync(CancellationToken cancel = default) => Task.FromResult(new MachineInfo("Test", null));
            public Task DisconnectAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            public Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default)
            {
                double z = Reported.Count > 0 ? Reported.Dequeue() : Z;
                return Task.FromResult(new MachineStatus(State, State.ToString())
                {
                    Homed = Homed,
                    Position = new MachinePosition(10, 20, 0),
                    MachinePosition = new MachinePosition(10 + OffsetX, 20 + OffsetY, z),
                });
            }

            public Task<double> GetFocusAsync(CancellationToken cancel = default) => Task.FromResult(40.0);

            public Task<double> MoveToFocusAsync(double thickness, double correction = 0, CancellationToken cancel = default)
            {
                Log.Add("focus");
                double target = 40 + thickness + correction;
                if (!Stuck) Z = target;
                return Task.FromResult(target);
            }

            public Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default)
            {
                Log.Add("upload:" + mode);
                AfterUpload?.Invoke();
                return Task.FromResult(new JobUpload(file.Name, false));
            }

            public Task StartAsync(CancellationToken cancel = default) { Log.Add("start"); return Task.CompletedTask; }
            public Task PauseAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public Task ResumeAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public Task StopAsync(CancellationToken cancel = default) => Task.CompletedTask;
        }

        private static CancellationToken Cancel => TestContext.Current.CancellationToken;

        private static readonly JobFile File = new("a.nc", "G90\n", Tool.Laser);

        private static Task Run(FakeLaser laser, double thickness = 3, JobFile file = null) =>
            LaserStart.RunAsync(laser, file ?? File, thickness, 0, null, Fast, laser.Stuck ? Short : TimeSpan.FromSeconds(20), Cancel);

        private static Polyline Square(double x) => new(new List<Point2D> { new(x, 0), new(x + 10, 0), new(x + 10, 10), new(x, 10), new(x, 0) });

        private static MachineProfile Profile => MachineProfile.SnapmakerA350T;

        // ---- Ablauf

        [Fact]
        public async Task Run_MovesToFocus_Uploads_ThenStarts()
        {
            var laser = new FakeLaser();
            await Run(laser);
            Assert.Equal(new[] { "focus", "upload:Select", "start" }, laser.Log);
        }

        [Fact]
        public async Task Run_WaitsUntilTheLaggingStatusSettles()
        {
            var laser = new FakeLaser();
            // Einzelner Treffer, dann der bekannte Sprung direkt nach G54, dann richtig.
            foreach (var z in new[] { 43.0, 84.7, 84.7 }) laser.Reported.Enqueue(z);
            await Run(laser);
            Assert.Empty(laser.Reported);
            Assert.Equal("start", laser.Log.Last());
        }

        [Fact]
        public async Task Run_HeightNotReached_NeitherUploadsNorStarts()
        {
            var laser = new FakeLaser { Stuck = true, Z = 60 };
            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => Run(laser));
            Assert.Equal(ConnectionProblem.NotReady, ex.Problem);
            Assert.Equal(new[] { "focus" }, laser.Log);
        }

        [Fact]
        public async Task Run_ChangedDuringUpload_DoesNotStart()
        {
            var moved = new FakeLaser();
            moved.AfterUpload = () => moved.Z = 50;
            var busy = new FakeLaser();
            busy.AfterUpload = () => busy.State = MachineState.Running;
            foreach (var laser in new[] { moved, busy })
            {
                await Assert.ThrowsAsync<MachineConnectionException>(() => Run(laser));
                Assert.DoesNotContain("start", laser.Log);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(double.NaN)]
        public async Task MissingThickness_NeverMoves(double thickness)
        {
            var laser = new FakeLaser();
            await Assert.ThrowsAsync<MachineConnectionException>(() => Run(laser, thickness));
            await Assert.ThrowsAsync<MachineConnectionException>(() => LaserStart.CheckAsync(laser, Build(3).Statistics, thickness, 0, null, Cancel));
            Assert.Empty(laser.Log);
        }

        [Fact]
        public async Task OtherToolOrDevice_NeverMoves()
        {
            var laser = new FakeLaser();
            await Assert.ThrowsAsync<ArgumentException>(() => Run(laser, 3, new JobFile("a.cnc", "", Tool.Spindle)));
            Assert.Empty(laser.Log);
            await using var octoPrint = new OctoPrintConnection("octopi.test", "");
            await Assert.ThrowsAsync<MachineConnectionException>(() => LaserStart.RunAsync(octoPrint, File, 3, 0, cancel: Cancel));
        }

        // ---- Prüfung vor der Abfrage

        [Fact]
        public async Task Check_GivesHeightAndPlaceOnTheBed_WithoutMoving()
        {
            var laser = new FakeLaser();
            var bed = new Bounds2D(0, 0, 320, 350);

            var check = await LaserStart.CheckAsync(laser, Build(3).Statistics, 3, -0.5, bed, Cancel);

            Assert.Equal(40, check.Focus);
            Assert.Equal(42.5, check.TargetZ, 6);
            Assert.Equal((100.0, 50.0, 110.0, 60.0), (check.Area.MinX, check.Area.MinY, check.Area.MaxX, check.Area.MaxY));
            Assert.False(check.OutsideBed);
            Assert.Empty(laser.Log);

            laser.OffsetX = 315;
            Assert.True((await LaserStart.CheckAsync(laser, Build(3).Statistics, 3, 0, bed, Cancel)).OutsideBed);
        }

        [Theory]
        [InlineData(MachineState.Running, true)]
        [InlineData(MachineState.Idle, false)]
        [InlineData(MachineState.Idle, null)]
        public async Task Check_NotReady_IsRefused(MachineState state, bool? homed) =>
            await Assert.ThrowsAsync<MachineConnectionException>(() =>
                LaserStart.CheckAsync(new FakeLaser { State = state, Homed = homed }, Build(3).Statistics, 3, 0, null, Cancel));

        // ---- G-Code

        private static GCodeFile Build(double material, bool dryRun = false, params LaserPass[] passes) =>
            GCodeFile.Build(Profile.ForDirectStart(material, dryRun),
                m => LaserJob.Run(m, passes.Length > 0 ? passes : new[] { new LaserPass(new[] { Square(0) }, material) }, 600, constantPower: true));

        private static List<double> ZSteps(GCodeFile file) => file.Lines.Where(l => l.StartsWith("G0 Z") && !l.StartsWith("G0 Z0 "))
            .Select(l => double.Parse(l.Substring(4), CultureInfo.InvariantCulture)).ToList();

        [Fact]
        public void OnePassOnTheSurface_HasNoZ()
        {
            var file = Build(1.6);
            Assert.Empty(ZSteps(file));
            Assert.DoesNotContain(file.Lines, l => l.StartsWith("G1 Z"));
        }

        [Fact]
        public void DeeperPasses_AreRelative_AndEndAtTheStartHeight()
        {
            var a = new[] { Square(0) };
            var b = new[] { Square(20) };
            // Drittel lassen sich nicht glatt runden; die Summe muss trotzdem 0 sein.
            var file = Build(1, false, new LaserPass(a, 1), new LaserPass(a, 0.6667), new LaserPass(a, 0.3333),
                new LaserPass(b, 1), new LaserPass(b, 0.6667), new LaserPass(b, 0.3333));

            Assert.Equal(new[] { -0.33, -0.34, 0.67, -0.33, -0.34, 0.67 }, ZSteps(file));
            Assert.Equal(-0.67, file.Statistics.MinZ, 6);
            var lines = file.Lines.ToList();
            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].StartsWith("G0 Z") || lines[i].StartsWith("G0 Z0 ")) continue;
                Assert.Equal(("G91", "G90"), (lines[i - 1], lines[i + 1]));
                // Nach der Z-Fahrt trägt die nächste Arbeitsbewegung wieder ihre Leistung.
                string next = lines.Skip(i + 1).FirstOrDefault(l => l.StartsWith("G1 X") || l.StartsWith("G1 Y"));
                if (next != null) Assert.Contains(" S255", next);
            }
        }

        [Fact]
        public void SeveralSteps_EachReturnToTheStartHeight()
        {
            var profile = Profile.ForDirectStart(3);
            Action<IMachine> job = m => LaserJob.Run(m, new[] { new LaserPass(new[] { Square(0) }, 3), new LaserPass(new[] { Square(0) }, 1.5) }, 600);
            Assert.Equal(new[] { -1.5, 1.5, -1.5, 1.5 }, ZSteps(JobSequence.Build(new[] { (profile, job), (profile, job) })));
        }

        [Fact]
        public void DryRun_HasTheSamePath_WithThreePercent()
        {
            var hot = Build(3);
            var cold = Build(3, dryRun: true);
            Assert.Contains(hot.Lines, l => l.Contains(" S255"));
            Assert.Contains(cold.Lines, l => l.EndsWith(" S8"));
            Assert.DoesNotContain(cold.Lines, l => l.StartsWith("G1") && l.Contains('S') && !l.EndsWith(" S8") && !l.EndsWith(" S0"));
            string Path(GCodeFile f) => string.Join("\n", f.Lines.Where(l => l.StartsWith("G0") || l.StartsWith("G1")).Select(l => l.Split(" S")[0]));
            Assert.Equal(Path(hot), Path(cold));
        }

        [Fact]
        public void DryRun_PowerIsAdjustable_Limited_AndTheSameForEveryStep()
        {
            string Powers(MachineProfile p) => string.Join(",", GCodeFile.Build(p, m => LaserJob.Run(m, new[] { Square(0) }, 600)).Lines
                .Where(l => l.StartsWith("G1 X") && l.Contains(" S")).Select(l => l.Split(" S")[1]).Distinct());

            Assert.Equal("13", Powers((Profile with { LaserDryRunPower = 5 }).ForDirectStart(3, dryRun: true)));
            Assert.Equal("0", Powers((Profile with { LaserDryRunPower = 0 }).ForDirectStart(3, dryRun: true)));
            // Höchstens 10 %, auch wenn im Profil mehr steht.
            Assert.Equal("26", Powers((Profile with { LaserDryRunPower = 100 }).ForDirectStart(3, dryRun: true)));

            // Schritte stellen ihre Leistung erst danach ein: 40 % werden auf 3 % begrenzt, 1 % bleibt 1 %.
            var dry = Profile.ForDirectStart(3, dryRun: true);
            Assert.Equal("8", Powers(dry with { LaserPower = 102 }));
            Assert.Equal("3", Powers(dry with { LaserPower = 3 }));

            Assert.Equal(3, MachineProfileStore.FromJson("{}").LaserDryRunPower);
            Assert.Null(MachineProfileStore.FromJson(MachineProfileStore.ToJson(dry)).LaserPowerLimit);
        }

        [Fact]
        public void NormalFiles_AreUnchanged_AndTheModeIsNeverSaved()
        {
            Assert.DoesNotContain(nameof(MachineProfile.LaserZFromStart), MachineProfileStore.ToJson(Profile.ForDirectStart(3)));
            Assert.Equal(0, MachineProfileStore.FromJson("{}").LaserFocusCorrection);
            var file = GCodeFile.Build(Profile, m => LaserJob.Run(m, new[] { Square(0) }, 600, 3));
            Assert.Empty(ZSteps(file));
        }

        [Fact]
        public void Focus_CanMove_WithFocusHeightOrDirectConnection()
        {
            Assert.False(Profile.CanMoveLaserFocus());
            Assert.True((Profile with { LaserFocusHeight = 10 }).CanMoveLaserFocus());
            Assert.True((Profile with { SnapmakerUrl = "http://snapmaker.test" }).CanMoveLaserFocus());
        }
    }
}
