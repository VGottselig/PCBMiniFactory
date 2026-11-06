using GerberLibrary.Core;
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
            var gs = GrbToPolygonsConverter.Load(TestData.Fixture("simple_board"), new GLogger());

            Assert.Contains(gs.PLSs, p => p.Layer == BoardLayer.Copper && p.Side == BoardSide.Top);
            Assert.Contains(gs.PLSs, p => p.Layer == BoardLayer.Copper && p.Side == BoardSide.Bottom);
            Assert.Contains(gs.PLSs, p => p.Layer == BoardLayer.Drill);
        }

        [Fact]
        public void Zip_GivesSamePolygonsAsFolder()
        {
            using (var temp = new TestData.TempDirectory())
            {
                var zipPath = Path.Combine(temp.Path, "board.zip");
                ZipFile.CreateFromDirectory(TestData.Fixture("simple_board"), zipPath);

                var fromZip = GrbToPolygonsConverter.GetCopperPolygons(
                    GrbToPolygonsConverter.Load(zipPath, new GLogger()), BoardSide.Top);
                var fromFolder = GrbToPolygonsConverter.GetCopperPolygons(
                    GrbToPolygonsConverter.Load(TestData.Fixture("simple_board"), new GLogger()), BoardSide.Top);

                Assert.Equal(fromFolder.Count, fromZip.Count);
                Assert.Equal(fromFolder.Sum(p => p.Count), fromZip.Sum(p => p.Count));
            }
        }

        [Fact]
        public void WithoutDrillFile_DoesNotThrow()
        {
            using (var temp = new TestData.TempDirectory())
            {
                foreach (var name in new[] { "board.gtl", "board.gbl" })
                    File.Copy(TestData.Fixture("simple_board", name), Path.Combine(temp.Path, name));

                var gs = GrbToPolygonsConverter.Load(temp.Path, new GLogger());

                Assert.NotEmpty(GrbToPolygonsConverter.GetCopperPolygons(gs, BoardSide.Top));
            }
        }
    }
}
