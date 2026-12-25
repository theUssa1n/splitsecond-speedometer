using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SpeedoSetup.Core;

static class CoreTests
{
    static int fails = 0;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }

    const string Sample =
        "/RaceSetupHUD/Chase:\r\n" +
        "\t'Target Player X' = 0.5 (0.0, 1.0);\r\n" +
        "\t'Zoom' = 1.0 (0.0, 1.0);\r\n" +
        "\r\n" +
        "/RaceSetupHUD/Bumper:\r\n" +
        "\t'Enable Speed Element' = false;\r\n" +
        "\t'Speed Element X' = 0.111 (0.0, 1.0);\r\n" +
        "\t'Speed Element Y' = 0.222 (0.0, 1.0);\r\n" +
        "\t'Target Player X' = 0.4 (0.0, 1.0);\r\n" +
        "\r\n" +
        "/RaceSetupHUD/Bonnet:\r\n" +
        "\t'Alpha' = 1.0 (0.0, 1.0);\r\n" +
        "/OtherRoot/Chase:\r\n" +
        "\t'Alpha' = 1.0 (0.0, 1.0);\r\n" +
        "/RaceSetupHUD/Splitscreen Horizontal:\r\n" +
        "\t'Alpha' = 1.0 (0.0, 1.0);\r\n";

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (string d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    // Checks that the result = original header+tags with extra blocks inserted, never altered.
    static bool AppearsAsSubsequenceBlocks(byte[] orig, byte[] res)
    {
        // header differs only in the length field (bytes 4..7)
        int nbits = orig[8] >> 3, body = 8 + (5 + 4 * nbits + 7) / 8 + 4;
        for (int i = 0; i < body; i++) { if (i >= 4 && i < 8) continue; if (orig[i] != res[i]) return false; }
        List<byte[]> otags = Tags(orig, body), rtags = Tags(res, body);
        int j = 0, added = 0;
        foreach (byte[] t in rtags)
        {
            if (j < otags.Count && Eq(t, otags[j])) j++; else added++;
        }
        return j == otags.Count && added == 6;
    }

    static List<byte[]> Tags(byte[] d, int pos)
    {
        List<byte[]> l = new List<byte[]>();
        while (pos < d.Length)
        {
            int start = pos, h = d[pos] | (d[pos + 1] << 8), len = h & 63; pos += 2;
            if (len == 63) { len = BitConverter.ToInt32(d, pos); pos += 4; }
            pos += len;
            byte[] t = new byte[pos - start]; Array.Copy(d, start, t, 0, t.Length); l.Add(t);
        }
        return l;
    }

    static bool Eq(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static string Section(string text, string header)
    {
        int a = text.IndexOf(header + "\r\n");
        if (a < 0) a = text.IndexOf(header + "\n");
        int b = text.IndexOf("\n/", a + 1);
        return b < 0 ? text.Substring(a) : text.Substring(a, b - a);
    }

    static void Main()
    {
        // ---- text level
        string o; List<string> found = new List<string>();
        bool ch = ParamsPatcher.PatchText(Sample, false, out o, found);
        Check(ch, "first run changes the file");
        Check(found.Count == 4 && found.Contains("Chase") && found.Contains("Bonnet") && found.Contains("Bumper") && found.Contains("Splitscreen Horizontal"), "finds exactly the 4 camera sections present (other root ignored)");
        Check(!o.Replace("\r\n", "").Contains("\n"), "CRLF preserved everywhere");

        string chase = Section(o, "/RaceSetupHUD/Chase:");
        int iT = chase.IndexOf("Enable Speed"), iX = chase.IndexOf("Speed Element X"), iY = chase.IndexOf("Speed Element Y"), iZ = chase.IndexOf("'Zoom'"), iTP = chase.IndexOf("Target Player X");
        Check(iT < iX && iX < iY && iY < iTP && iTP < iZ, "Chase: keys inserted in alphabetical order");
        Check(chase.Contains("'Speed Element X' = 0.060 (0.0, 1.0);") && chase.Contains("'Speed Element Y' = 0.225 (0.0, 1.0);"), "Chase: tuned values written");
        string bonnet = Section(o, "/RaceSetupHUD/Bonnet:");
        Check(bonnet.Contains("= -0.250 (0.0, 1.0);") && bonnet.Contains("= 0.765 (0.0, 1.0);") && bonnet.Contains("'Enable Speed Element' = true;"), "Bonnet gets keys now");
        Check(Section(o, "/RaceSetupHUD/Splitscreen Horizontal:").Contains("= -0.200 (0.0, 1.0);"), "Splitscreen Horizontal values");
        string bumper = Section(o, "/RaceSetupHUD/Bumper:");
        Check(bumper.Contains("= 0.111 ") && bumper.Contains("= false;"), "existing Bumper keys kept without reset");
        Check(Section(o, "/OtherRoot/Chase:").Equals(Section(Sample, "/OtherRoot/Chase:")), "other-root section untouched");

        string o2; ch = ParamsPatcher.PatchText(o, false, out o2, null);
        Check(!ch && o2 == o, "second run is a no-op (idempotent)");

        string o3; ch = ParamsPatcher.PatchText(o, true, out o3, null);
        bumper = Section(o3, "/RaceSetupHUD/Bumper:");
        Check(ch && bumper.Contains("'Speed Element X' = -0.250 (0.0, 1.0);") && bumper.Contains("'Speed Element Y' = 0.765 (0.0, 1.0);"), "reset overwrites existing X/Y");
        Check(bumper.Contains("'Enable Speed Element' = false;"), "reset never touches the Enable flag");
        string o4; ch = ParamsPatcher.PatchText(o3, true, out o4, null);
        Check(!ch, "reset run is idempotent");

        string lfOnly = Sample.Replace("\r\n", "\n"), o5;
        ParamsPatcher.PatchText(lfOnly, false, out o5, null);
        Check(o5.IndexOf('\r') < 0, "LF-only file stays LF-only");

        // ---- folder level
        string tmp = Path.Combine(Path.GetTempPath(), "speedo_test_" + Guid.NewGuid().ToString("N"));
        string hud = Path.Combine(tmp, "Deferred/GameModeHUDs");
        Directory.CreateDirectory(hud);
        Directory.CreateDirectory(Path.Combine(tmp, "Deferred/UI/HUD"));
        Encoding raw = Encoding.GetEncoding(28591);
        File.WriteAllBytes(Path.Combine(hud, "QuickRace.params"), raw.GetBytes(Sample));
        File.WriteAllBytes(Path.Combine(hud, "TimeTrial.params"), raw.GetBytes(Sample));
        File.WriteAllBytes(Path.Combine(hud, "HelicopterMulti.params"), raw.GetBytes("/Heli/Thing:\r\n\t'A' = 1 (0,1);\r\n"));
        byte[] hbefore = File.ReadAllBytes(Path.Combine(hud, "HelicopterMulti.params"));

        GameInfo gi = GameLocator.Locate(tmp);
        Check(gi.Ok, "locator accepts a DC folder");
        Check(GameLocator.Locate(Path.Combine(tmp, "Deferred")).Ok, "locator accepts the Deferred folder");
        Check(GameLocator.Locate(hud).Ok, "locator accepts GameModeHUDs itself");

        List<FileReport> rep = ParamsPatcher.Run(gi.HudDir, false, false);
        Check(rep.Count == 3 && rep.FindAll(r => r.State == FileState.Pending).Count == 2 && rep.FindAll(r => r.State == FileState.NoSections).Count == 1, "scan: 2 pending, 1 without sections");
        Check(!File.Exists(Path.Combine(hud, "QuickRace.params.bak")), "scan writes nothing");

        rep = ParamsPatcher.Run(gi.HudDir, false, true);
        Check(rep.FindAll(r => r.State == FileState.Updated).Count == 2, "apply updates both camera-bearing modes");
        Check(File.Exists(Path.Combine(hud, "QuickRace.params.bak")) && File.Exists(Path.Combine(hud, "TimeTrial.params.bak")), ".bak created");
        Check(!File.Exists(Path.Combine(hud, "HelicopterMulti.params.bak")), "no .bak for skipped file");
        byte[] hafter = File.ReadAllBytes(Path.Combine(hud, "HelicopterMulti.params"));
        Check(hbefore.Length == hafter.Length && Convert.ToBase64String(hbefore) == Convert.ToBase64String(hafter), "skipped file byte-identical");
        Check(Convert.ToBase64String(File.ReadAllBytes(Path.Combine(hud, "QuickRace.params.bak"))) == Convert.ToBase64String(raw.GetBytes(Sample)), ".bak equals original");

        rep = ParamsPatcher.Run(gi.HudDir, false, true);
        Check(rep.FindAll(r => r.State == FileState.UpToDate).Count == 2, "second apply: up to date");
        // a later run must not overwrite the good backup
        ParamsPatcher.Run(gi.HudDir, true, true);
        Check(Convert.ToBase64String(File.ReadAllBytes(Path.Combine(hud, "QuickRace.params.bak"))) == Convert.ToBase64String(raw.GetBytes(Sample)), ".bak is not overwritten by later runs");

        List<string> errs = new List<string>();
        int n = Restore.Run(gi, errs);
        Check(n == 2 && errs.Count == 0 && Convert.ToBase64String(File.ReadAllBytes(Path.Combine(hud, "QuickRace.params"))) == Convert.ToBase64String(raw.GetBytes(Sample)), "restore puts originals back");

        Directory.CreateDirectory(Path.Combine(tmp, "data"));
        File.WriteAllText(Path.Combine(tmp, "data/Resident.ark"), "x");
        Check(!GameLocator.Locate(tmp).Ok, "locator rejects Steam/ark build");
        Check(!GameLocator.Locate(Path.Combine(Path.GetTempPath(), "nope_" + Guid.NewGuid().ToString("N"))).Ok, "locator rejects missing folder");
        Directory.Delete(tmp, true);

        // ---- real DC sample (Deferred.zip), if present
        string sample = Environment.GetEnvironmentVariable("SPEEDO_SAMPLE");
        if (!string.IsNullOrEmpty(sample) && Directory.Exists(sample))
        {
            string work = Path.Combine(Path.GetTempPath(), "speedo_real_" + Guid.NewGuid().ToString("N"));
            CopyDir(sample, work);
            GameInfo rg = GameLocator.Locate(work);
            Check(rg.Ok, "real sample: locator ok");

            List<FileReport> rr = ParamsPatcher.Run(rg.HudDir, false, false);
            int pend = rr.FindAll(r => r.State == FileState.Pending).Count;
            Check(pend == 13 && rr.FindAll(r => r.State == FileState.NoSections).Count == 0, "real sample: all 13 modes have camera views and are ready (pending=" + pend + ")");
            Check(rr.Find(r => r.Name == "Demolition").Sections.Count == 3, "real sample: Demolition has 3 views (no splitscreen)");
            Check(rr.Find(r => r.Name == "QuickRace").Sections.Count == 5, "real sample: QuickRace has 5 views");

            // the injected-only guarantee: after patching, removing our three keys gives the original back
            string orig = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(Path.Combine(rg.HudDir, "QuickRace.params")));
            ParamsPatcher.Run(rg.HudDir, false, true);
            string now = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(Path.Combine(rg.HudDir, "QuickRace.params")));
            List<string> kept = new List<string>();
            foreach (string line in now.Split('\n')) if (line.IndexOf("Speed Element") < 0) kept.Add(line);
            Check(string.Join("\n", kept.ToArray()) == orig, "real sample: patched file minus our 3 keys == original, byte for byte");
            Check(ParamsPatcher.Run(rg.HudDir, false, false).FindAll(r => r.State == FileState.UpToDate).Count == 13, "real sample: second scan says installed");

            // gfx
            byte[] g0 = File.ReadAllBytes(rg.GfxPath);
            GfxStatus st0 = GfxInjector.Inspect(g0, 16);
            Check(st0.State == GfxState.NotInstalled, "real gfx: original is 'ready to apply'");
            byte[] g1 = GfxInjector.Inject(g0, 16);
            Check(g1.Length > g0.Length, "real gfx: injected (" + g0.Length + " -> " + g1.Length + " bytes)");
            Check(GfxInjector.Inspect(g1, 16).State == GfxState.Installed, "real gfx: now reports installed");
            Check(GfxInjector.Inspect(g1, 20).State == GfxState.HaloDiffers, "real gfx: different halo value is detected");
            byte[] g2 = GfxInjector.SetGlow(g1, 20);
            Check(g2.Length == g1.Length && GfxInjector.Inspect(g2, 20).State == GfxState.Installed, "real gfx: halo adjusted in place");
            bool threw = false; try { GfxInjector.Inject(g1, 16); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "real gfx: refuses to inject twice");

            // every original byte is still there, in order, with only our blocks added
            Check(AppearsAsSubsequenceBlocks(g0, g1), "real gfx: original tags are a byte-identical subsequence of the result");
            Directory.Delete(work, true);
        }
        else Console.WriteLine("SKIP real sample (set SPEEDO_SAMPLE to the extracted Deferred folder's parent)");

        Console.WriteLine(fails == 0 ? "ALL PASSED" : (fails + " FAILED"));
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
