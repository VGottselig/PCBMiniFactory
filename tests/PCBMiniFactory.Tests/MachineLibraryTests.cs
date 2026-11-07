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

            library.Save(MachineProfile.Default with { Name = "Werkstatt/Fräse", LaserPower = 42 });
            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal(42, reopened.Find("Werkstatt/Fräse").LaserPower);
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
            MachineProfileStore.Save(MachineProfile.Default with { Name = "Alter Umbau", LaserPower = 99 }, Path.Combine(temp.Path, "machine-profile.json"));

            var library = MachineLibrary.Open(temp.Path);

            Assert.Equal("Alter Umbau", library.Selected.Name);
            Assert.Equal(99, library.Selected.LaserPower);
            Assert.Equal(3, library.Profiles.Count);
        }

        [Fact]
        public void BrokenFile_IsReported_NotFatal()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);
            File.WriteAllText(Path.Combine(library.MachinesFolder, "kaputt.json"), "{ kein json");

            var reopened = MachineLibrary.Open(temp.Path);

            Assert.Equal(2, reopened.Profiles.Count);
            Assert.Single(reopened.LoadErrors);
        }

        [Fact]
        public void UniqueName_AddsNumber()
        {
            using var temp = new TestData.TempDirectory();
            var library = MachineLibrary.Open(temp.Path);

            Assert.Equal("Neue Maschine", library.UniqueName("Neue Maschine"));
            library.Save(MachineProfile.Default with { Name = "Neue Maschine" });
            Assert.Equal("Neue Maschine 2", library.UniqueName("Neue Maschine"));
        }
    }
}
