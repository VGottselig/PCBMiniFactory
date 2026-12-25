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
    /// <summary>Starting drilling and milling from the app: heights, air run and when it must not start. Without a machine.</summary>
    public class CncStartTests
    {
        private sealed class FakeCnc : IMachineConnection, IJobControl, ISpindleHead
        {
            public readonly List<string> Log = new();
            public MachineState State = MachineState.Idle;
            public bool? Homed = true;
            public MachinePosition Origin = new(100, 50, 41.7);
            public Action AfterUpload;
            public string Content;

            public bool IsConnected => true;
            public Task<MachineInfo> ConnectAsync(CancellationToken cancel = default) => Task.FromResult(new MachineInfo("Test", null));
            public Task DisconnectAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            public Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default) => Task.FromResult(new MachineStatus(State, State.ToString())
            {
                Homed = Homed,
                Position = new MachinePosition(10, 20, 3),
                MachinePosition = new MachinePosition(10 + Origin.X, 20 + Origin.Y, 3 + Origin.Z),
            });

            public Task<MachineStatus> ReadSpindleOriginAsync(CancellationToken cancel = default) => GetStatusAsync(cancel);

            public Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default)
            {
                Log.Add("upload:" + mode + ":" + file.Tool);
                Content = file.Content;
                AfterUpload?.Invoke();
                return Task.FromResult(new JobUpload(file.Name, false));
            }

            public Task StartAsync(CancellationToken cancel = default) { Log.Add("start"); return Task.CompletedTask; }
            public Task PauseAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public Task ResumeAsync(CancellationToken cancel = default) => Task.CompletedTask;
            public Task StopAsync(CancellationToken cancel = default) => Task.CompletedTask;
        }

        private const double Thickness = 1.6;

        private static CancellationToken Cancel => TestContext.Current.CancellationToken;

        private static MachineProfile Profile => MachineProfile.SnapmakerA350T;

        /// <summary>Two holes, drilled 1 mm through, 2 mm safe distance.</summary>
        private static GCodeFile Build(MachineProfile profile) =>
            GCodeFile.Build(profile, m => DrillJob.Run(m, new[] { new Point2D(5, 5), new Point2D(20, 10) }, new DrillSettings { MaterialHeight = Thickness }));

        private static GCodeFile Build(SpindleZero zero, bool airRun) =>
            Build(CncStart.ProfileFor(Profile, zero, Thickness, Build(Profile).Statistics, airRun));

        private static List<double> Heights(GCodeFile file) => file.Lines.Where(l => l.StartsWith("G1 Z"))
            .Select(l => double.Parse(l.Substring(4), CultureInfo.InvariantCulture)).ToList();

        private static Task<CncStartCheck> Check(FakeCnc cnc, Bounds2D? bed = null) => CncStart.CheckAsync(cnc, Build(Profile).Statistics, bed, Cancel);

        // ---- Heights

        [Fact]
        public void ZeroOnTheBase_IsTheSameFileAsSaved() =>
            Assert.Equal(Build(Profile).Lines, Build(SpindleZero.Base, false).Lines);

        [Fact]
        public void ZeroOnTheSurface_ShiftsEveryHeightByTheThickness()
        {
            var file = Build(SpindleZero.Surface, false);

            // Approach 5 mm and travel 2 mm above the surface, bottom of the hole 1 mm below the underside.
            Assert.Equal(new[] { 5, -2.6, 2, -2.6, 2 }, Heights(file));
            Assert.Equal(-2.6, file.Statistics.MinZ, 6);
            Assert.Contains("M3 P100", file.Lines);
        }

        [Theory]
        [InlineData(SpindleZero.Base, Thickness)]
        [InlineData(SpindleZero.Surface, 0)]
        public void AirRun_StaysAboveTheMaterial_WithTheSpindleOff(SpindleZero zero, double surface)
        {
            var (real, air) = (Build(zero, false), Build(zero, true));

            Assert.All(Heights(air), z => Assert.True(z >= surface + CncStart.AirClearance - 1e-9, "Z " + z));
            Assert.DoesNotContain(air.Lines, l => l.StartsWith("M3") || l.StartsWith("M4 "));
            Assert.Equal(real.Lines.Where(l => l.Contains('X')), air.Lines.Where(l => l.Contains('X')).Select(l => l));
        }

        [Fact]
        public void StartOnlySettings_AreNeverSaved()
        {
            string json = MachineProfileStore.ToJson(Profile with { SpindleZShift = 7, SpindleDisabled = true });
            Assert.DoesNotContain("SpindleZShift", json);
            Assert.DoesNotContain("SpindleDisabled", json);
        }

        // ---- Check and procedure

        [Fact]
        public async Task Check_GivesOriginAndPlaceOnTheBed()
        {
            var cnc = new FakeCnc();
            var bed = new Bounds2D(0, 0, 320, 350);

            var check = await Check(cnc, bed);

            Assert.Equal(41.7, check.Origin.Z, 6);
            Assert.Equal((105.0, 55.0, 120.0, 60.0), (check.Area.MinX, check.Area.MinY, check.Area.MaxX, check.Area.MaxY));
            Assert.False(check.OutsideBed);
            Assert.Empty(cnc.Log);

            cnc.Origin = new(310, 50, 41.7);
            check = await Check(cnc, bed);
            Assert.True(check.OutsideBed);
            await Assert.ThrowsAsync<MachineConnectionException>(() => CncStart.RunAsync(cnc, "a.cnc", Build(SpindleZero.Base, false), check, false, null, Cancel));
            Assert.Empty(cnc.Log);
        }

        [Fact]
        public async Task Check_WithoutZeroOrNotReady_IsRefused()
        {
            foreach (var cnc in new[]
            {
                new FakeCnc { Origin = new(0, 0, 0) },
                new FakeCnc { State = MachineState.Running },
                new FakeCnc { Homed = false },
            })
                await Assert.ThrowsAsync<MachineConnectionException>(() => Check(cnc));
        }

        [Fact]
        public async Task Run_UploadsAsCnc_ThenStarts()
        {
            var cnc = new FakeCnc();
            var file = Build(SpindleZero.Surface, false);
            await CncStart.RunAsync(cnc, "a.cnc", file, await Check(cnc), false, null, Cancel);
            Assert.Equal(new[] { "upload:Select:Spindle", "start" }, cnc.Log);
            Assert.Equal(file.ToText(), cnc.Content);
        }

        [Fact]
        public async Task Run_OriginChanged_DoesNotStart()
        {
            var before = new FakeCnc();
            var check = await Check(before);
            before.Origin = new(100, 50, 40);
            await Assert.ThrowsAsync<MachineConnectionException>(() => CncStart.RunAsync(before, "a.cnc", Build(SpindleZero.Base, false), check, false, null, Cancel));
            Assert.Empty(before.Log);

            // Home pressed on the touchscreen during the upload.
            var during = new FakeCnc();
            check = await Check(during);
            during.AfterUpload = () => during.Origin = default;
            await Assert.ThrowsAsync<MachineConnectionException>(() => CncStart.RunAsync(during, "a.cnc", Build(SpindleZero.Base, false), check, false, null, Cancel));
            Assert.DoesNotContain("start", during.Log);
        }

        [Fact]
        public async Task Run_DeeperThanTheMachine_OrSpindleInTheAirRun_IsRefused()
        {
            var low = new FakeCnc { Origin = new(100, 50, 2) };
            var check = await Check(low);
            await Assert.ThrowsAsync<MachineConnectionException>(() => CncStart.RunAsync(low, "a.cnc", Build(SpindleZero.Surface, false), check, false, null, Cancel));
            Assert.Empty(low.Log);

            // Custom start commands in the profile switch the spindle on.
            var cnc = new FakeCnc();
            var air = Build(CncStart.ProfileFor(Profile with { SpindleStartCommands = "M03 S1000" }, SpindleZero.Base, Thickness, Build(Profile).Statistics, true));
            check = await Check(cnc);
            await Assert.ThrowsAsync<MachineConnectionException>(() => CncStart.RunAsync(cnc, "a.cnc", air, check, true, null, Cancel));
            Assert.Empty(cnc.Log);
        }

        [Fact]
        public async Task SameHeightAfterAToolChange_IsNoticed()
        {
            var check = await Check(new FakeCnc());
            Assert.True(CncStart.LooksUnmeasured(check, "Drill bit 0.8 mm", 41.7, "Drill bit 0.4 mm"));
            Assert.False(CncStart.LooksUnmeasured(check, "Drill bit 0.8 mm", 41.7, "Drill bit 0.8 mm"));
            Assert.False(CncStart.LooksUnmeasured(check, "Drill bit 0.8 mm", 41.2, "Drill bit 0.4 mm"));
            Assert.False(CncStart.LooksUnmeasured(check, "Drill bit 0.8 mm", null, null));
        }
    }
}
