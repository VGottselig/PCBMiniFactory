using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace PCBMiniFactory.Toolpath
{
    /// <summary>Result of an offset calculation.</summary>
    public sealed class ToolpathSet
    {
        /// <summary>The first path around the contour, for display.</summary>
        public IReadOnlyList<Polyline> Outlines { get; init; } = new List<Polyline>();

        /// <summary>All paths in the order in which they are run.</summary>
        public IReadOnlyList<Polyline> Passes { get; init; } = new List<Polyline>();
    }
}
