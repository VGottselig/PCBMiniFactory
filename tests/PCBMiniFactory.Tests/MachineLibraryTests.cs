using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class MachineLibraryTests
    {
        [Fact]
        public void NewLibrary_ContainsTemplates_AndSelectsOne()
        {
            using var temp = new TestData.TempDirectory();

            var library = MachineLibrary.Open(temp.Path);

            Assert.Contains(library.Profiles, p => p.Name == MachineProfile.Default.Name);
            Assert.Contains(library.Profiles, p => p.Name == MachineProfile.SnapmakerA350T.Name);
            Assert.NotNull(library.Selected);
        }

        [Fact]
        public void Selection_IsRemembered()
        {
            using var temp = new TestData.TempDirectory();
            MachineLibrary.Open(temp.Path).Select(MachineProfile.SnapmakerA350T.Name);

            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal(MachineProfile.SnapmakerA350T.Name, reopened.Selected.Name);
        }

        [Fact]
        public void Save_NewMachine_IsListedAfterReopen()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);

            library.Save(MachineProfile.Default with { Name = "Workshop/Mill", LaserPower = 42 });
            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal(42, reopened.Find("Workshop/Mill").LaserPower);
        }

        [Fact]
        public void Save_DuplicateName_IsRejected()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);

            Assert.Throws<ArgumentException>(() => library.Save(MachineProfile.Default));
            Assert.Throws<ArgumentException>(() => library.Save(MachineProfile.Default with { Name = "  " }));
        }

        [Fact]
        public void Rename_SelectedMachine_KeepsSelection_AndRemovesOldFile()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);
            library.Select(MachineProfile.SnapmakerA350T.Name);
            int files = Directory.GetFiles(library.MachinesFolder).Length;

            library.Save(MachineProfile.SnapmakerA350T with { Name = "Snapmaker Keller" }, MachineProfile.SnapmakerA350T.Name);
            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal("Snapmaker Keller", reopened.Selected.Name);
            Assert.Null(reopened.Find(MachineProfile.SnapmakerA350T.Name));
            Assert.Equal(files, Directory.GetFiles(library.MachinesFolder).Length);
        }

        [Fact]
        public void Edit_WithoutRename_UpdatesValues()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);

            library.Save(MachineProfile.SnapmakerA350T with { LaserPower = 25 }, MachineProfile.SnapmakerA350T.Name);

            Assert.Equal(25, MachineLibrary.Open(temp.Path).Find(MachineProfile.SnapmakerA350T.Name).LaserPower);
        }

        [Fact]
        public void Delete_SelectedMachine_SelectsAnother_ButNeverTheLast()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);
            library.Select(MachineProfile.SnapmakerA350T.Name);

            library.Delete(MachineProfile.SnapmakerA350T.Name);

            Assert.Single(library.Profiles);
            Assert.Equal(library.Profiles[0].Name, library.Selected.Name);
            Assert.Throws<InvalidOperationException>(() => library.Delete(library.Selected.Name));
        }

        [Fact]
        public void LegacySingleProfile_IsImported()
        {
            using var temp = new TestData.TempDirectory();
            MachineProfileStore.Save(MachineProfile.Default with { Name = "Old conversion", LaserPower = 99 }, Path.Combine(temp.Path, "machine-profile.json"));

            var library = MachineLibrary.Open(temp.Path);

            Assert.Equal("Old conversion", library.Selected.Name);
            Assert.Equal(99, library.Selected.LaserPower);
            Assert.Equal(3, library.Profiles.Count);
        }

        [Fact]
        public void BrokenFile_IsReported_NotFatal()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);
            File.WriteAllText(Path.Combine(library.MachinesFolder, "broken.json"), "{ not json");

            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal(2, reopened.Profiles.Count);
            Assert.Single(reopened.LoadErrors);
        }

        [Fact]
        public void DataFile_TakesOverTheFormerName_OnlyOnce()
        {
            using var temp = new TestData.TempDirectory();
            string former = Path.Combine(temp.Path, "alt.json"), current = Path.Combine(temp.Path, "new.json");
            File.WriteAllText(former, "1");

            Assert.Equal(current, MachineLibrary.DataFile(temp.Path, "new.json", "alt.json"));
            Assert.Equal("1", File.ReadAllText(current));
            Assert.False(File.Exists(former));

            // The current file is never overwritten.
            File.WriteAllText(former, "2");
            Assert.Equal(current, MachineLibrary.DataFile(temp.Path, "new.json", "alt.json"));
            Assert.Equal("1", File.ReadAllText(current));
        }

        [Fact]
        public void PortableVersion_KeepsItsSettingsNextToTheProgram()
        {
            using var temp = new TestData.TempDirectory();
            Assert.EndsWith("PCBMiniFactory", MachineLibrary.RootFor(temp.Path));

            string data = Path.Combine(temp.Path, "data");
            Directory.CreateDirectory(data);
            Assert.Equal(data, MachineLibrary.RootFor(temp.Path));
        }

        [Fact]
        public void UniqueName_AddsNumber()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);

            Assert.Equal("New machine", library.UniqueName("New machine"));
            library.Save(MachineProfile.Default with { Name = "New machine" });
            Assert.Equal("New machine 2", library.UniqueName("New machine"));
        }
    }
}
