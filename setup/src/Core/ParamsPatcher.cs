using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SpeedoSetup.Core
{
    public enum FileState { NoSections, Pending, UpToDate, Updated, Failed }

    public sealed class FileReport
    {
        public string Name;
        public List<string> Sections = new List<string>();
        public FileState State;
        public string Detail = "";
    }

    /// <summary>
    /// Additive editor for GameModeHUDs\*.params. It never touches a key the game
    /// ships with; it only adds / (optionally) overwrites our own three keys in the
    /// six camera sections.
    /// </summary>
    public static class ParamsPatcher
    {
        const string Indent = "\t";
        // Latin-1 round-trips every byte, so the file is never re-encoded.
        static readonly Encoding Raw = Encoding.GetEncoding(28591);

        // ---------------------------------------------------------------
        // Text level (pure, unit-testable)
        // ---------------------------------------------------------------
        public static bool PatchText(string text, bool resetPositions, out string result, List<string> sectionsFound)
        {
            string eol = "\r\n";
            int lf = text.IndexOf('\n');
            if (lf >= 0 && (lf == 0 || text[lf - 1] != '\r')) eol = "\n";

            List<string> lines = SplitLines(text);
            List<string> output = new List<string>(lines.Count + 8);
            bool changed = false;

            int i = 0;
            while (i < lines.Count)
            {
                if (!IsSectionHeader(lines[i])) { output.Add(lines[i]); i++; continue; }

                int end = i + 1;
                while (end < lines.Count && !IsSectionHeader(lines[end])) end++;

                output.Add(lines[i]);
                SectionRule rule = Rules.FindByHeader(lines[i]);
                List<string> body = lines.GetRange(i + 1, end - i - 1);
                if (rule != null)
                {
                    if (sectionsFound != null) sectionsFound.Add(rule.Name);
                    if (EditSection(body, rule, resetPositions)) changed = true;
                }
                output.AddRange(body);
                i = end;
            }

            result = changed ? JoinLines(output, eol) : text;
            return changed;
        }

        static bool EditSection(List<string> body, SectionRule rule, bool reset)
        {
            bool changed = false;
            // Enable flag: seeded only when missing, so a manual "= false" survives.
            if (!HasKey(body, Rules.EnableKey))
                changed |= SetKey(body, Rules.EnableKey, Indent + "'" + Rules.EnableKey + "' = true;");
            if (reset || !HasKey(body, Rules.XKey))
                changed |= SetKey(body, Rules.XKey, Indent + "'" + Rules.XKey + "' = " + rule.X + " (0.0, 1.0);");
            if (reset || !HasKey(body, Rules.YKey))
                changed |= SetKey(body, Rules.YKey, Indent + "'" + Rules.YKey + "' = " + rule.Y + " (0.0, 1.0);");
            return changed;
        }

        static bool SetKey(List<string> body, string key, string desired)
        {
            for (int i = 0; i < body.Count; i++)
            {
                string k;
                if (!LineKey(body[i], out k) || k != key) continue;
                if (body[i] == desired) return false;
                body[i] = desired;
                return true;
            }

            // Not there: insert where the game's serialiser would (alphabetical key order).
            int at = -1, lastKey = -1;
            for (int i = 0; i < body.Count; i++)
            {
                string k;
                if (!LineKey(body[i], out k)) continue;
                lastKey = i;
                if (string.CompareOrdinal(k, key) > 0) { at = i; break; }
            }
            if (at < 0) at = lastKey + 1;   // after the last key, before trailing blank lines
            body.Insert(at, desired);
            return true;
        }

        static bool HasKey(List<string> body, string key)
        {
            foreach (string line in body)
            {
                string k;
                if (LineKey(line, out k) && k == key) return true;
            }
            return false;
        }

        // "'Some Key' = 1.0 (0.0, 1.0);" -> "Some Key"
        static bool LineKey(string line, out string key)
        {
            key = null;
            int open = line.IndexOf('\'');
            if (open < 0) return false;
            int close = line.IndexOf('\'', open + 1);
            if (close < 0) return false;
            if (line.IndexOf('=', close + 1) < 0) return false;
            key = line.Substring(open + 1, close - open - 1);
            return true;
        }

        // Any "/Something/Leaf:" line starts a new section, whatever its root.
        static bool IsSectionHeader(string line)
        {
            if (line.Length == 0 || line[0] != '/') return false;
            string t = line.TrimEnd(' ', '\t', '\r', '\n');
            return t.Length > 0 && t[t.Length - 1] == ':';
        }

        static List<string> SplitLines(string text)
        {
            List<string> lines = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n') continue;
                int len = i - start;
                if (len > 0 && text[i - 1] == '\r') len--;
                lines.Add(text.Substring(start, len));
                start = i + 1;
            }
            if (start < text.Length)
            {
                string last = text.Substring(start);
                if (last.EndsWith("\r")) last = last.Substring(0, last.Length - 1);
                lines.Add(last);
            }
            return lines;
        }

        static string JoinLines(List<string> lines, string eol)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string l in lines) { sb.Append(l); sb.Append(eol); }
            return sb.ToString();
        }

        // ---------------------------------------------------------------
        // Folder level
        // ---------------------------------------------------------------
        /// <summary>Analyses (apply=false) or patches (apply=true) every .params file in the folder.</summary>
        public static List<FileReport> Run(string hudDir, bool resetPositions, bool apply)
        {
            List<FileReport> reports = new List<FileReport>();
            string[] files = Directory.GetFiles(hudDir, "*.params", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string path in files)
            {
                FileReport rep = new FileReport();
                rep.Name = Path.GetFileNameWithoutExtension(path);
                try
                {
                    string text = Raw.GetString(File.ReadAllBytes(path));
                    string patched;
                    bool changed = PatchText(text, resetPositions, out patched, rep.Sections);

                    if (rep.Sections.Count == 0) { rep.State = FileState.NoSections; rep.Detail = "no camera sections"; }
                    else if (!changed) { rep.State = FileState.UpToDate; }
                    else if (!apply) { rep.State = FileState.Pending; }
                    else
                    {
                        BackupOnce(path);
                        WriteAtomic(path, Raw.GetBytes(patched));
                        rep.State = FileState.Updated;
                    }
                }
                catch (Exception ex)
                {
                    rep.State = FileState.Failed;
                    rep.Detail = ex.Message;
                }
                reports.Add(rep);
            }
            return reports;
        }

        /// <summary>The original is kept once; later runs never overwrite a good backup.</summary>
        public static void BackupOnce(string path)
        {
            string bak = path + ".bak";
            if (!File.Exists(bak)) File.Copy(path, bak, false);
        }

        public static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".speedo-tmp";
            File.WriteAllBytes(tmp, data);
            try { File.Copy(tmp, path, true); }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }
}
