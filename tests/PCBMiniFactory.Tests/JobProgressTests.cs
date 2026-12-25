using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Which paths of a running job have already been lasered, from line and head position of the device.</summary>
    public class JobProgressTests
    {
        private static Polyline Square(double x) => new(new List<Point2D> { new(x, 0), new(x + 10, 0), new(x + 10, 10), new(x, 10), new(x, 0) });

        private static readonly Action<IMachine> Job = m => LaserJob.Run(m,
            new[] { new LaserPass(Enumerable.Range(0, 5).Select(i => Square(20 * i + 0.00012)).ToList(), 3), new LaserPass(new[] { Square(0) }, 1.5) }, 600);

        private static (GCodeFile File, IReadOnlyList<SimulatedMove> Moves) Build(bool dryRun = false)
        {
            var simulated = new SimulatedMachine(MachineProfile.SnapmakerA350T);
            Job(simulated);
            return (GCodeFile.Build(MachineProfile.SnapmakerA350T.ForDirectStart(3, dryRun), Job), simulated.Moves);
        }

        private static MachineStatus Status(GCodeFile file, int line, Point2D? head = null, MachineState state = MachineState.Running, int less = 0) => new(state, "")
        {
            CurrentLine = line - less,
            TotalLines = file.Lines.Count - less,
            Position = head is Point2D p ? new MachinePosition(p.X, p.Y, 0) : null,
        };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MoveLines_PointAtTheCommandOfEachMove(bool dryRun)
        {
            var (file, moves) = Build(dryRun);
            Assert.Equal(moves.Count, file.MoveLines.Count);
            double x = 0, y = 0;
            for (int i = 0; i < moves.Count; i++)
            {
                // Shorter than the rounding: there is no command for it in the file, but the move is counted anyway.
                if (Math.Abs(moves[i].To.X - moves[i].From.X) + Math.Abs(moves[i].To.Y - moves[i].From.Y) < 0.005) continue;
                string line = file.Lines[file.MoveLines[i] - 1];
                Assert.StartsWith(moves[i].Rapid ? "G0" : "G1", line);
                foreach (var word in line.Split(' '))
                {
                    if (word[0] == 'X') x = double.Parse(word[1..], System.Globalization.CultureInfo.InvariantCulture);
                    if (word[0] == 'Y') y = double.Parse(word[1..], System.Globalization.CultureInfo.InvariantCulture);
                }
                Assert.Equal(moves[i].To.X, x, 0.011);
                Assert.Equal(moves[i].To.Y, y, 0.011);
            }
        }

        [Fact]
        public void WithoutPosition_CountsUpToTheLine()
        {
            var (file, moves) = Build();
            foreach (int less in new[] { 0, 5 })
            {
                var progress = new JobProgress(file, moves);
                progress.Update(Status(file, file.MoveLines[6], less: less));
                Assert.Equal(7, progress.Done);
                progress.Update(Status(file, file.MoveLines[7] - 1, less: less));
                Assert.Equal(7, progress.Done);
            }
        }

        [Fact]
        public void HeadBehindTheLine_CountsUpToTheHead_AndNeverGoesBack()
        {
            var (file, moves) = Build();
            var progress = new JobProgress(file, moves);
            // The fourth square has already been read, the head is still on the right edge of the second.
            int head = moves.ToList().FindIndex(m => m.LaserOn && Math.Abs(m.From.X - 30) < 0.1 && Math.Abs(m.To.X - 30) < 0.1);
            progress.Update(Status(file, file.MoveLines[17], new Point2D(30, 5)));
            Assert.Equal(head + 1, progress.Done);
            progress.Update(Status(file, file.MoveLines[18], new Point2D(5, 10)));
            Assert.Equal(head + 1, progress.Done);
            // Head far away from all paths: then the line counts.
            progress.Update(Status(file, file.MoveLines[18], new Point2D(200, 200)));
            Assert.Equal(19, progress.Done);
        }

        [Fact]
        public void SecondPassOverTheSamePath_IsNotTakenForTheFirst()
        {
            var (file, moves) = Build();
            var progress = new JobProgress(file, moves);
            int last = moves.ToList().FindLastIndex(m => m.LaserOn);
            var middle = new Point2D((moves[last].From.X + moves[last].To.X) / 2, (moves[last].From.Y + moves[last].To.Y) / 2);
            progress.Update(Status(file, file.MoveLines[last], middle));
            Assert.Equal(last + 1, progress.Done);
        }

        [Fact]
        public void End_AllRead_IsComplete_OtherwiseStaysWhereItStopped()
        {
            var (file, moves) = Build();
            var done = new JobProgress(file, moves);
            var stopped = new JobProgress(file, moves);
            done.Update(Status(file, file.Lines.Count, new Point2D(30, 5)));
            stopped.Update(Status(file, file.MoveLines[17], new Point2D(30, 5)));
            int at = stopped.Done;
            foreach (var progress in new[] { done, stopped })
            {
                progress.Update(null);
                progress.Update(Status(file, 0, state: MachineState.Idle));
                Assert.False(progress.Ended);
                progress.Update(Status(file, 0, state: MachineState.Idle));
                Assert.True(progress.Ended);
            }
            Assert.Equal(moves.Count, done.Done);
            Assert.InRange(at, 1, moves.Count - 1);
            Assert.Equal(at, stopped.Done);
        }

        [Fact]
        public void StaleOrForeignStatus_DoesNotCount()
        {
            var (file, moves) = Build();
            var progress = new JobProgress(file, moves);
            progress.Update(new MachineStatus(MachineState.Running, "") { CurrentLine = 900, TotalLines = 1000 });
            Assert.Equal(0, progress.Done);
            // The same file again: at first the status still shows the end of the previous run.
            progress.Update(Status(file, file.Lines.Count));
            Assert.Equal(moves.Count, progress.Done);
            progress.Update(Status(file, file.MoveLines[2]));
            Assert.Equal(3, progress.Done);
        }

        [Fact]
        public void NeverStarted_EndsAfterAWhile()
        {
            var (file, moves) = Build();
            var progress = new JobProgress(file, moves);
            for (int i = 0; i < 19; i++) progress.Update(Status(file, 0, state: MachineState.Idle));
            Assert.False(progress.Ended);
            progress.Update(Status(file, 0, state: MachineState.Idle));
            Assert.True(progress.Ended);
        }
    }
}
