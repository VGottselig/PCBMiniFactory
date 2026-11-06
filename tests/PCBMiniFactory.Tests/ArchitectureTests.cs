using GCodeGenerator;
using PCBMiniFactory.Core;
using System.Linq;
using System.Reflection;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Hält GerberLibrary aus den Schichten heraus, die nichts davon wissen sollen.</summary>
    public class ArchitectureTests
    {
        private static string[] ReferencedNames(Assembly assembly) =>
            assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        [Fact]
        public void Core_HasNoGerberLibraryReference()
        {
            Assert.DoesNotContain("GerberLibrary.Core", ReferencedNames(typeof(Polygon).Assembly));
        }

        [Fact]
        public void GCodeGenerator_HasNoGerberLibraryReference()
        {
            Assert.DoesNotContain("GerberLibrary.Core", ReferencedNames(typeof(LaserGCodeWriter).Assembly));
        }
    }
}
