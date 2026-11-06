using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class GerberImportTests
    {
        [Fact]
        public void Folder_DetectsAllLayers()
        {
            var board = GerberBoard.Load(TestData.Fixture("simple_board"));

            Assert.True(board.HasLayer(LayerKind.Copper, BoardSide.Top));
            Assert.True(board.HasLayer(LayerKind.Copper, BoardSide.Bottom));
            Assert.True(board.HasLayer(LayerKind.Drill, BoardSide.Both));
        }

        [Fact]
        public void Zip_GivesSamePolygonsAsFolder()
        {
            using (var temp = new TestData.TempDirectory())
            {
                var zipPath = Path.Combine(temp.Path, "board.zip");
                ZipFile.CreateFromDirectory(TestData.Fixture("simple_board"), zipPath);

                var fromZip = GerberBoard.Load(zipPath).GetCopperPolygons(BoardSide.Top);
                var fromFolder = GerberBoard.Load(TestData.Fixture("simple_board")).GetCopperPolygons(BoardSide.Top);

                Assert.Equal(fromFolder.Count, fromZip.Count);
                Assert.Equal(fromFolder.SelectMany(p => p.Points), fromZip.SelectMany(p => p.Points));
            }
        }

        [Fact]
        public void WithoutDrillFile_DoesNotThrow()
        {
            using (var temp = new TestData.TempDirectory())
            {
                foreach (var name in new[] { "board.gtl", "board.gbl" })
                    File.Copy(TestData.Fixture("simple_board", name), Path.Combine(temp.Path, name));

                var board = GerberBoard.Load(temp.Path);

                Assert.NotEmpty(board.GetCopperPolygons(BoardSide.Top));
            }
        }

        [Fact]
        public void MissingPath_Throws()
        {
            Assert.Throws<FileNotFoundException>(() => GerberBoard.Load(TestData.Fixture("gibt_es_nicht")));
        }
    }
}
