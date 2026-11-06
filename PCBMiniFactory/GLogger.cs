using System;

namespace PCBMiniFactory
{
    public class GLogger : GerberLibrary.ProgressLog
    {
        public override void AddString(string text, float progress = -1)
        {
            Console.WriteLine(text + " " + progress.ToString());
        }
    }
}
