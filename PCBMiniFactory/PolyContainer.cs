using GerberLibrary.Core.Primitives;
using System.Collections.Generic;

namespace PCBMiniFactory
{
    public class PolyContainer
    {
        public List<PolyLine> Shapes { get; set; } = new List<PolyLine>();
        public List<PolyLine> OffsetShapes { get; set; } = new List<PolyLine>();
    }
}
