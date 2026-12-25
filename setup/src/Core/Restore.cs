using System;
using System.Collections.Generic;
using System.IO;

namespace SpeedoSetup.Core
{
    /// <summary>Puts back the .bak copies this tool made (params files and DialsInfo.gfx).</summary>
    public static class Restore
    {
        public static int Run(GameInfo game, List<string> errors)
        {
            int restored = 0;
            List<string> targets = new List<string>();
            foreach (string bak in Directory.GetFiles(game.HudDir, "*.params.bak"))
                targets.Add(bak);
            if (File.Exists(game.GfxPath + ".bak")) targets.Add(game.GfxPath + ".bak");

            foreach (string bak in targets)
            {
                try
                {
                    string original = bak.Substring(0, bak.Length - 4);
                    File.Copy(bak, original, true);
                    restored++;
                }
                catch (Exception ex) { errors.Add(Path.GetFileName(bak) + ": " + ex.Message); }
            }
            return restored;
        }
    }
}
