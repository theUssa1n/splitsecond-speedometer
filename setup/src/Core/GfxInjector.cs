using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SpeedoSetup.Core
{
    public enum GfxState
    {
        Missing,          // DialsInfo.gfx not found
        Unsupported,      // compressed or unexpected structure - will not be touched
        NotInstalled,     // original movie: ready to inject
        Installed,        // our speed element is in there and the halo matches
        HaloDiffers       // installed, but the halo blur differs from the chosen value
    }

    public sealed class GfxStatus
    {
        public GfxState State;
        public string Detail = "";
        public double CurrentBlur;   // valid when installed
    }

    /// <summary>
    /// Adds the speedometer to DialsInfo.gfx by appending our own tags (font stub, two text fields,
    /// the clip sprite, one DoAction and one export). Every tag of the original movie is copied
    /// byte for byte; only the file-length field in the header is updated.
    /// </summary>
    public static class GfxInjector
    {
        public const double OriginalGlow = 12.0;
        public const double DefaultGlow = 16.0;

        // 'readTxt' NUL, filter count 1, filter id 2 (Glow), color 00 00 00 FF (black, opaque)
        static readonly byte[] GlowMarker =
        {
            0x72,0x65,0x61,0x64,0x54,0x78,0x74,0x00, 0x01, 0x02, 0x00,0x00,0x00,0xFF
        };

        sealed class Tag
        {
            public int Type;
            public int Start;      // offset of the tag header
            public int DataStart;
            public int DataLen;
            public int End { get { return DataStart + DataLen; } }
        }

        // ------------------------------------------------------------------ parsing
        static bool Parse(byte[] d, out int bodyStart, out List<Tag> tags, out string error)
        {
            bodyStart = 0; tags = new List<Tag>(); error = null;
            if (d.Length < 20) { error = "file too small"; return false; }
            bool gfx = d[0] == 'G' && d[1] == 'F' && d[2] == 'X';
            bool fws = d[0] == 'F' && d[1] == 'W' && d[2] == 'S';
            if (!gfx && !fws) { error = "compressed or unknown movie format"; return false; }
            if (ReadU32(d, 4) != (uint)d.Length) { error = "length field does not match file size"; return false; }

            int nbits = d[8] >> 3;
            bodyStart = 8 + (5 + 4 * nbits + 7) / 8 + 4;
            int pos = bodyStart;
            bool sawEnd = false;
            while (pos + 2 <= d.Length)
            {
                int h = d[pos] | (d[pos + 1] << 8);
                Tag t = new Tag();
                t.Type = h >> 6;
                t.Start = pos;
                int len = h & 63;
                pos += 2;
                if (len == 63)
                {
                    if (pos + 4 > d.Length) { error = "truncated tag"; return false; }
                    len = (int)ReadU32(d, pos);
                    pos += 4;
                }
                t.DataStart = pos;
                t.DataLen = len;
                if (len < 0 || t.End > d.Length) { error = "tag runs past end of file"; return false; }
                tags.Add(t);
                pos = t.End;
                if (t.Type == 0) { sawEnd = true; break; }
            }
            if (!sawEnd || pos != d.Length) { error = "movie structure not recognised"; return false; }
            return true;
        }

        // ------------------------------------------------------------------ detection
        public static GfxStatus Inspect(byte[] gfx, double wantedBlur)
        {
            GfxStatus st = new GfxStatus();
            int bodyStart; List<Tag> tags; string err;
            if (!Parse(gfx, out bodyStart, out tags, out err))
            {
                st.State = GfxState.Unsupported; st.Detail = err; return st;
            }

            if (HasSpeedElement(gfx, tags))
            {
                int at = IndexOf(gfx, GlowMarker, 0);
                if (at < 0 || IndexOf(gfx, GlowMarker, at + 1) >= 0)
                {
                    st.State = GfxState.Installed;     // installed by another build: leave alone
                    st.Detail = "installed";
                    return st;
                }
                st.CurrentBlur = ReadU32(gfx, at + GlowMarker.Length) / 65536.0;
                bool same = Math.Abs(st.CurrentBlur - wantedBlur) < 0.01;
                st.State = same ? GfxState.Installed : GfxState.HaloDiffers;
                return st;
            }
            st.State = GfxState.NotInstalled;
            return st;
        }

        static bool HasSpeedElement(byte[] d, List<Tag> tags)
        {
            byte[] export = Encoding.ASCII.GetBytes(GfxPayload.ExportName + "\0");
            byte[] setSpeed = Encoding.ASCII.GetBytes("SetSpeed\0");
            foreach (Tag t in tags)
            {
                if ((t.Type == 56 || t.Type == 12) &&
                    (IndexOf(d, export, t.DataStart, t.End) >= 0 || IndexOf(d, setSpeed, t.DataStart, t.End) >= 0))
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ injection
        /// <summary>Returns the original movie plus our tags. Throws if the movie cannot be injected safely.</summary>
        public static byte[] Inject(byte[] src, double blurPixels)
        {
            if (blurPixels < 1 || blurPixels > 64) throw new ArgumentOutOfRangeException("blurPixels");

            int bodyStart; List<Tag> tags; string err;
            if (!Parse(src, out bodyStart, out tags, out err)) throw new InvalidDataException("DialsInfo.gfx: " + err);
            if (HasSpeedElement(src, tags)) throw new InvalidOperationException("The speed element is already installed.");

            HashSet<int> used = UsedCharacterIds(src, tags);
            int[] needed = { GfxPayload.SpriteId, GfxPayload.ShadowTextId, GfxPayload.ReadTextId, GfxPayload.FontId };
            foreach (int id in needed)
                if (used.Contains(id)) throw new InvalidDataException("Character id " + id + " is already used in DialsInfo.gfx.");

            // Where our definitions go: right after the largest root DoAction (as in the verified build).
            int largest = -1, firstPlacement = -1;
            for (int i = 0; i < tags.Count; i++)
            {
                Tag t = tags[i];
                if (t.Type == 12 && (largest < 0 || t.DataLen > tags[largest].DataLen)) largest = i;
                if (firstPlacement < 0 && (t.Type == 4 || t.Type == 26 || t.Type == 70 || t.Type == 1)) firstPlacement = i;
            }
            if (largest < 0 || firstPlacement < 0 || largest >= firstPlacement)
                throw new InvalidDataException("DialsInfo.gfx: expected root layout not found.");

            // ExportAssets must come before the first placement tag.
            byte[] payload = BuildDefinitions(blurPixels);
            byte[] export = MakeTag(56, Hex(GfxPayload.ExportHex));

            MemoryStream ms = new MemoryStream(src.Length + payload.Length + export.Length + 16);
            int insertDefs = tags[largest].End;
            int insertExport = tags[firstPlacement].Start;
            ms.Write(src, 0, insertDefs);
            ms.Write(payload, 0, payload.Length);
            ms.Write(src, insertDefs, insertExport - insertDefs);
            ms.Write(export, 0, export.Length);
            ms.Write(src, insertExport, src.Length - insertExport);

            byte[] result = ms.ToArray();
            WriteU32(result, 4, (uint)result.Length);

            // Re-parse our own output: it must be a well-formed movie with our element in it.
            if (!Parse(result, out bodyStart, out tags, out err)) throw new InvalidDataException("Injected movie is invalid: " + err);
            return result;
        }

        static byte[] BuildDefinitions(double blurPixels)
        {
            byte[] font = Hex(GfxPayload.FontHex);          WriteU16(font, 0, GfxPayload.FontId);
            byte[] shadow = Hex(GfxPayload.ShadowTextHex);  PatchFont(shadow);
            byte[] read = Hex(GfxPayload.ReadTextHex);      PatchFont(read);
            byte[] sprite = Hex(GfxPayload.SpriteHex);
            byte[] doAction = Hex(GfxPayload.DoActionHex);
            SetBlur(sprite, blurPixels);

            MemoryStream ms = new MemoryStream();
            Append(ms, MakeTag(75, font));
            Append(ms, MakeTag(37, shadow));
            Append(ms, MakeTag(37, read));
            Append(ms, MakeTag(39, sprite));
            Append(ms, MakeTag(12, doAction));
            return ms.ToArray();
        }

        // DefineEditText: id(2) rect flags(2) fontId(2) ... ; the font id sits right after the two flag bytes.
        static void PatchFont(byte[] edit)
        {
            int nbits = edit[2] >> 3;
            int p = 2 + (5 + 4 * nbits + 7) / 8;     // after id + RECT
            int flags1 = edit[p];
            if ((flags1 & 0x01) == 0) throw new InvalidDataException("payload text field has no font");
            WriteU16(edit, p + 2, GfxPayload.FontId);
        }

        // ------------------------------------------------------------------ halo
        /// <summary>Changes the glow blur (both axes) of an already installed element, in place.</summary>
        public static byte[] SetGlow(byte[] gfx, double blurPixels)
        {
            if (blurPixels < 1 || blurPixels > 64) throw new ArgumentOutOfRangeException("blurPixels");
            int at = IndexOf(gfx, GlowMarker, 0);
            if (at < 0 || IndexOf(gfx, GlowMarker, at + 1) >= 0)
                throw new InvalidDataException("GlowFilter of 'readTxt' not found exactly once.");
            byte[] copy = (byte[])gfx.Clone();
            SetBlur(copy, blurPixels, at);
            return copy;
        }

        static void SetBlur(byte[] data, double blurPixels, int markerAt = -1)
        {
            if (markerAt < 0)
            {
                markerAt = IndexOf(data, GlowMarker, 0);
                if (markerAt < 0 || IndexOf(data, GlowMarker, markerAt + 1) >= 0)
                    throw new InvalidDataException("GlowFilter marker not found exactly once.");
            }
            int p = markerAt + GlowMarker.Length;        // BlurX, BlurY: FIXED 16.16
            uint fixedBlur = (uint)Math.Round(blurPixels * 65536.0);
            WriteU32(data, p, fixedBlur);
            WriteU32(data, p + 4, fixedBlur);
        }

        // ------------------------------------------------------------------ install
        public static void Write(string installedPath, byte[] data)
        {
            string dir = Path.GetDirectoryName(installedPath);
            if (!Directory.Exists(dir)) throw new DirectoryNotFoundException("Deferred\\UI\\HUD was not found.");
            if (File.Exists(installedPath)) ParamsPatcher.BackupOnce(installedPath);
            ParamsPatcher.WriteAtomic(installedPath, data);
        }

        // ------------------------------------------------------------------ helpers
        static HashSet<int> UsedCharacterIds(byte[] d, List<Tag> tags)
        {
            HashSet<int> used = new HashSet<int>();
            foreach (Tag t in tags)
            {
                switch (t.Type)
                {
                    case 2: case 6: case 7: case 10: case 11: case 14: case 20: case 21: case 22: case 32: case 33:
                    case 34: case 35: case 36: case 37: case 39: case 46: case 48: case 75: case 83: case 84:
                    case 87: case 91: case 1001:
                        if (t.DataLen >= 2) used.Add(d[t.DataStart] | (d[t.DataStart + 1] << 8));
                        break;
                    case 56: // ExportAssets: count, then (id, name\0)*
                    case 57: // ImportAssets
                    case 71: // ImportAssets2
                        CollectAssetIds(d, t, used);
                        break;
                }
            }
            return used;
        }

        static void CollectAssetIds(byte[] d, Tag t, HashSet<int> used)
        {
            try
            {
                int p = t.DataStart, end = t.End;
                if (t.Type != 56) { while (p < end && d[p] != 0) p++; p++; }      // url
                if (t.Type == 71) p += 2;                                         // reserved bytes
                if (p + 2 > end) return;
                int count = d[p] | (d[p + 1] << 8); p += 2;
                for (int i = 0; i < count && p + 2 <= end; i++)
                {
                    used.Add(d[p] | (d[p + 1] << 8)); p += 2;
                    while (p < end && d[p] != 0) p++;
                    p++;
                }
            }
            catch { }
        }

        static byte[] MakeTag(int type, byte[] data)
        {
            MemoryStream ms = new MemoryStream();
            if (data.Length < 63)
            {
                int h = (type << 6) | data.Length;
                ms.WriteByte((byte)h); ms.WriteByte((byte)(h >> 8));
            }
            else
            {
                int h = (type << 6) | 63;
                ms.WriteByte((byte)h); ms.WriteByte((byte)(h >> 8));
                byte[] l = new byte[4]; WriteU32(l, 0, (uint)data.Length);
                ms.Write(l, 0, 4);
            }
            ms.Write(data, 0, data.Length);
            return ms.ToArray();
        }

        static void Append(MemoryStream ms, byte[] b) { ms.Write(b, 0, b.Length); }

        static byte[] Hex(string s)
        {
            byte[] b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        static uint ReadU32(byte[] b, int p) { return (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24)); }
        static void WriteU16(byte[] b, int p, int v) { b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); }
        static void WriteU32(byte[] b, int p, uint v) { b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24); }

        static int IndexOf(byte[] h, byte[] n, int from) { return IndexOf(h, n, from, h.Length); }
        static int IndexOf(byte[] h, byte[] n, int from, int to)
        {
            for (int i = from; i <= to - n.Length; i++)
            {
                int j = 0;
                while (j < n.Length && h[i + j] == n[j]) j++;
                if (j == n.Length) return i;
            }
            return -1;
        }
    }
}
