using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace PCBMiniFactory.Toolpath
{
    /// <summary>Ergebnis einer Offset-Berechnung.</summary>
    public sealed class ToolpathSet
    {
        /// <summary>Die erste Bahn um die Kontur, zum Anzeigen.</summary>
        public IReadOnlyList<Polyline> Outlines { get; init; } = new List<Polyline>();

        /// <summary>Alle Bahnen in Fahrreihenfolge.</summary>
        public IReadOnlyList<Polyline> Passes { get; init; } = new List<Polyline>();
    }
}
