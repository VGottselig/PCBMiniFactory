using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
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
        public void Machine_KnowsOnlyCore()
        {
            var names = ReferencedNames(typeof(IMachine).Assembly);

            Assert.DoesNotContain("GerberLibrary.Core", names);
            Assert.DoesNotContain("PCBMiniFactory.Import", names);
            Assert.DoesNotContain("PCBMiniFactory.Toolpath", names);
        }

        [Fact]
        public void Workflow_DoesNotKnowGerberFiles()
        {
            var names = ReferencedNames(typeof(PCBMiniFactory.Workflow.ProcessPlan).Assembly);

            Assert.DoesNotContain("GerberLibrary.Core", names);
            Assert.DoesNotContain("PCBMiniFactory.Import", names);
        }
    }
}
