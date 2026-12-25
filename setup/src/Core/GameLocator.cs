using System;
using System.IO;

namespace SpeedoSetup.Core
{
    public sealed class GameInfo
    {
        public string Root;       // folder that holds SplitSecond.exe (when known)
        public string Deferred;   // ...\Deferred
        public string HudDir;     // ...\Deferred\GameModeHUDs
        public string GfxPath;    // ...\Deferred\UI\HUD\DialsInfo.gfx
        public string Error;      // null when the folder is a usable DC build
        public bool Ok { get { return Error == null; } }
    }

    /// <summary>Finds a Retail/DC (loose-file) install. Steam/ark builds are rejected.</summary>
    public static class GameLocator
    {
        public static GameInfo Locate(string folder)
        {
            GameInfo info = new GameInfo();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                info.Error = "Folder not found.";
                return info;
            }

            // Accept the game folder, its Deferred folder, or GameModeHUDs itself.
            string deferred = null;
            string name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            if (Directory.Exists(Path.Combine(folder, "Deferred")))
                deferred = Path.Combine(folder, "Deferred");
            else if (string.Equals(name, "Deferred", StringComparison.OrdinalIgnoreCase))
                deferred = folder;
            else if (string.Equals(name, "GameModeHUDs", StringComparison.OrdinalIgnoreCase))
            {
                DirectoryInfo up = Directory.GetParent(folder);
                if (up != null) deferred = up.FullName;
            }

            if (deferred == null)
            {
                info.Error = "No Deferred folder here. Pick the game folder (next to SplitSecond.exe).";
                return info;
            }

            info.Deferred = deferred;
            DirectoryInfo gameRoot = Directory.GetParent(deferred);
            info.Root = gameRoot != null ? gameRoot.FullName : deferred;
            info.HudDir = Path.Combine(deferred, "GameModeHUDs");
            info.GfxPath = Path.Combine(deferred, Path.Combine("UI", Path.Combine("HUD", "DialsInfo.gfx")));

            if (File.Exists(Path.Combine(info.Root, Path.Combine("data", "Resident.ark"))) ||
                File.Exists(Path.Combine(info.Root, "Resident.ark")))
            {
                info.Error = "Steam build (Resident.ark) detected. This tool supports the DC build only.";
                return info;
            }
            if (!Directory.Exists(info.HudDir))
            {
                info.Error = "Deferred\\GameModeHUDs was not found - not a DC build.";
                return info;
            }
            return info;
        }
    }
}
