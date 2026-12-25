using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SpeedoSetup.Core;

namespace SpeedoSetup
{
    /// <summary>
    /// Single custom-drawn window (GDI+), same look as SplitSecondTrainer: dark cards, switches,
    /// accent button, footer with a hint line. Layout is in logical pixels and scaled by the DPI.
    /// </summary>
    sealed class MainForm : Form
    {
        // ------------------------------------------------------------------ palette
        static readonly Color Bg = Color.FromArgb(14, 16, 22);
        static readonly Color Card = Color.FromArgb(23, 26, 35);
        static readonly Color CardHover = Color.FromArgb(29, 33, 44);
        static readonly Color Border = Color.FromArgb(38, 43, 56);
        static readonly Color TextCol = Color.FromArgb(233, 236, 242);
        static readonly Color Sub = Color.FromArgb(140, 148, 166);
        static readonly Color Accent = Color.FromArgb(255, 107, 44);
        static readonly Color Ok = Color.FromArgb(61, 220, 132);
        static readonly Color Warn = Color.FromArgb(245, 185, 66);
        static readonly Color Bad = Color.FromArgb(255, 92, 92);
        static readonly Color TrackOff = Color.FromArgb(52, 58, 74);
        static readonly Color Knob = Color.FromArgb(245, 246, 250);

        // ------------------------------------------------------------------ layout (logical px)
        const float W = 540f, Pad = 20f, HeaderH = 78f, TitleH = 26f, Gap = 14f, RowH = 40f;
        const float ListHead = 26f, ListRowH = 26f, ListVisible = 7f, FooterH = 72f;

        static readonly RectangleF PillR = new RectangleF(W - Pad - 190f, 26f, 190f, 28f);
        static readonly RectangleF FolderTitleR = new RectangleF(Pad, 78f, W - 2 * Pad, TitleH);
        static readonly RectangleF FolderCard = new RectangleF(Pad, 104f, W - 2 * Pad, 52f);
        static readonly RectangleF BrowseR = new RectangleF(W - Pad - 14f - 88f, 104f + 12f, 88f, 28f);
        static readonly RectangleF InstallTitleR = new RectangleF(Pad, 170f, W - 2 * Pad, TitleH);
        static readonly RectangleF InstallCard = new RectangleF(Pad, 196f, W - 2 * Pad, 3 * RowH);
        static readonly RectangleF ModesTitleR = new RectangleF(Pad, 330f, W - 2 * Pad, TitleH);
        static readonly RectangleF ModesCard = new RectangleF(Pad, 356f, W - 2 * Pad, ListHead + ListVisible * ListRowH + 8f);
        const float FooterY = 586f;
        static readonly RectangleF HintR = new RectangleF(Pad, FooterY + 8f, 270f, 56f);
        static readonly RectangleF InstallBtnR = new RectangleF(W - Pad - 104f, FooterY + 17f, 104f, 34f);
        static readonly RectangleF RestoreBtnR = new RectangleF(W - Pad - 104f - 10f - 104f, FooterY + 17f, 104f, 34f);
        const float TotalH = FooterY + FooterH;

        enum Hit { None = -1, Browse, ParamsRow, Overwrite, Gfx, Restore, Install, ListRow, Scrollbar }
        static readonly Hit[] TabOrder = { Hit.Browse, Hit.Overwrite, Hit.Gfx, Hit.Restore, Hit.Install };

        sealed class ListRow
        {
            public string Name, Sections, Status, Detail;
            public Color Dot;
        }

        // ------------------------------------------------------------------ state
        GameInfo game;
        readonly List<ListRow> rows = new List<ListRow>();
        bool overwrite, gfxOn = true;
        bool canInstall, canRestore;
        string message = "";
        Color messageColor = Sub;

        float scale = 1f;
        float scroll;                     // logical px
        Hit hover = Hit.None; int hoverRow = -1;
        Hit focus = Hit.Browse; bool kbd;
        bool dragging; float dragY, dragScroll;
        float animOverwrite, animGfx;
        readonly Timer timer = new Timer();

        FontFamily family;
        Font fTitle, fBody, fSmall, fTiny, fSec;

        public MainForm(string startFolder)
        {
            Text = "Split/Second Speedometer Setup";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(TotalH * scale));
            MakeFonts();

            animGfx = gfxOn ? 1f : 0f;
            timer.Interval = 16;
            timer.Tick += delegate { Tick(); };

            string start = string.IsNullOrEmpty(startFolder) ? AppDomain.CurrentDomain.BaseDirectory : startFolder;
            SetFolder(start);
        }

        // ------------------------------------------------------------------ fonts / window
        void MakeFonts()
        {
            try { family = new FontFamily("Segoe UI"); } catch { family = FontFamily.GenericSansSerif; }
            fTitle = new Font(family, 21f, FontStyle.Bold, GraphicsUnit.Pixel);
            fBody = new Font(family, 14.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            fSmall = new Font(family, 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTiny = new Font(family, 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            fSec = new Font(family, 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
            }
            catch { /* older Windows: keep the normal title bar */ }
        }

        // ------------------------------------------------------------------ actions
        void SetFolder(string folder)
        {
            game = GameLocator.Locate(folder);
            if (game.Ok) { /* path shown is the game root */ }
            scroll = 0;
            Rescan();
        }

        void Browse()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Select the Split/Second folder (the one next to SplitSecond.exe)";
                if (game != null && game.Root != null && Directory.Exists(game.Root)) d.SelectedPath = game.Root;
                if (d.ShowDialog(this) == DialogResult.OK) SetFolder(d.SelectedPath);
            }
        }

        void Rescan()
        {
            rows.Clear();
            canInstall = false; canRestore = false;

            if (game == null || !game.Ok)
            {
                message = game != null && game.Error != null ? game.Error : "";
                messageColor = Bad;
                Invalidate();
                return;
            }

            List<FileReport> reports;
            try { reports = ParamsPatcher.Run(game.HudDir, overwrite, false); }
            catch (Exception ex) { message = ex.Message; messageColor = Bad; Invalidate(); return; }

            int pending = 0, modes = 0, none = 0;
            foreach (FileReport r in reports)
            {
                if (r.State == FileState.NoSections) none++; else modes++;
                if (r.State == FileState.Pending) pending++;
                rows.Add(MakeRow(r));
            }

            bool gfxPending = false;
            if (gfxOn)
            {
                GfxStatus gs = ReadGfx();
                ListRow row = new ListRow();
                row.Name = "DialsInfo.gfx"; row.Sections = "HUD movie";
                switch (gs.State)
                {
                    case GfxState.NotInstalled:
                    case GfxState.HaloDiffers:
                        row.Status = "ready to apply"; row.Dot = Warn; gfxPending = true;
                        row.Detail = "DialsInfo.gfx: the speed element will be added."; break;
                    case GfxState.Installed:
                        row.Status = "installed"; row.Dot = Ok;
                        row.Detail = "DialsInfo.gfx: the speed element is already installed."; break;
                    case GfxState.Missing:
                        row.Status = "not found"; row.Dot = Bad;
                        row.Detail = "DialsInfo.gfx was not found in Deferred\\UI\\HUD."; break;
                    default:
                        row.Status = "skipped"; row.Dot = Bad;
                        row.Detail = "DialsInfo.gfx is not a movie this tool can add to (" + gs.Detail + ")."; break;
                }
                rows.Add(row);
            }

            canInstall = modes > 0 && (pending > 0 || gfxPending);
            canRestore = HasBackups();
            int toChange = pending + (gfxPending ? 1 : 0);
            message = modes + " game modes with camera views" + (none > 0 ? " (" + none + " skipped)" : "") + ".  "
                    + (toChange == 0 ? "Nothing to change." : toChange + " file(s) to change.");
            messageColor = Sub;
            ClampScroll();
            Invalidate();
        }

        ListRow MakeRow(FileReport r)
        {
            ListRow row = new ListRow();
            row.Name = r.Name;
            row.Sections = r.Sections.Count > 0 ? ShortNames(r.Sections) : "-";
            switch (r.State)
            {
                case FileState.Pending:
                    row.Status = "ready to apply"; row.Dot = Warn;
                    row.Detail = r.Name + ": the speed element will be added to " + r.Sections.Count + " camera view(s)."; break;
                case FileState.UpToDate:
                    row.Status = "installed"; row.Dot = Ok;
                    row.Detail = r.Name + ": the speed element is already installed."; break;
                case FileState.Updated:
                    row.Status = "updated"; row.Dot = Ok;
                    row.Detail = r.Name + ": updated."; break;
                case FileState.Failed:
                    row.Status = "failed"; row.Dot = Bad;
                    row.Detail = r.Name + ": " + r.Detail; break;
                default:
                    row.Status = "no camera views"; row.Dot = Sub;
                    row.Detail = r.Name + " has no camera view, so there is nothing to add."; break;
            }
            return row;
        }

        static string ShortNames(List<string> names)
        {
            List<string> shown = new List<string>();
            foreach (SectionRule rule in Rules.All)
            {
                if (!names.Contains(rule.Name)) continue;
                shown.Add(rule.Name.Replace("Splitscreen Horizontal", "Split-H").Replace("Splitscreen Vertical", "Split-V"));
            }
            return string.Join(", ", shown.ToArray());
        }

        GfxStatus ReadGfx()
        {
            if (!File.Exists(game.GfxPath)) { GfxStatus m = new GfxStatus(); m.State = GfxState.Missing; return m; }
            return GfxInjector.Inspect(File.ReadAllBytes(game.GfxPath), GfxInjector.DefaultGlow);
        }

        bool HasBackups()
        {
            try
            {
                if (File.Exists(game.GfxPath + ".bak")) return true;
                return Directory.GetFiles(game.HudDir, "*.params.bak").Length > 0;
            }
            catch { return false; }
        }

        void Install()
        {
            if (!canInstall || game == null || !game.Ok) return;
            try
            {
                List<FileReport> reports = ParamsPatcher.Run(game.HudDir, overwrite, true);
                int failed = 0, updated = 0;
                foreach (FileReport r in reports)
                {
                    if (r.State == FileState.Failed) failed++;
                    if (r.State == FileState.Updated) updated++;
                }

                if (gfxOn && File.Exists(game.GfxPath))
                {
                    byte[] cur = File.ReadAllBytes(game.GfxPath);
                    GfxStatus gs = GfxInjector.Inspect(cur, GfxInjector.DefaultGlow);
                    if (gs.State == GfxState.NotInstalled)
                    {
                        GfxInjector.Write(game.GfxPath, GfxInjector.Inject(cur, GfxInjector.DefaultGlow));
                        updated++;
                    }
                    else if (gs.State == GfxState.HaloDiffers)
                    {
                        GfxInjector.Write(game.GfxPath, GfxInjector.SetGlow(cur, GfxInjector.DefaultGlow));
                        updated++;
                    }
                }

                Rescan();
                if (failed > 0)
                {
                    message = failed + " file(s) failed. Close the game and run again (as administrator if needed).";
                    messageColor = Bad;
                }
                else
                {
                    message = "Done - " + updated + " file(s) updated. Originals are kept as .bak.";
                    messageColor = Ok;
                }
                Invalidate();
            }
            catch (Exception ex)
            {
                message = ex.Message + "  Close the game and run again (as administrator if needed).";
                messageColor = Bad;
                Invalidate();
            }
        }

        void DoRestore()
        {
            if (!canRestore || game == null || !game.Ok) return;
            if (MessageBox.Show(this,
                    "Put back the original .params files and DialsInfo.gfx from their .bak copies?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            List<string> errors = new List<string>();
            int n = Restore.Run(game, errors);
            Rescan();
            if (errors.Count > 0) { message = errors[0]; messageColor = Bad; }
            else { message = "Restored " + n + " file(s)."; messageColor = Ok; }
            Invalidate();
        }

        void Activate(Hit h)
        {
            switch (h)
            {
                case Hit.Browse: Browse(); break;
                case Hit.Overwrite: overwrite = !overwrite; StartAnim(); Rescan(); break;
                case Hit.Gfx: gfxOn = !gfxOn; StartAnim(); Rescan(); break;
                case Hit.Restore: DoRestore(); break;
                case Hit.Install: Install(); break;
            }
        }

        bool IsEnabled(Hit h)
        {
            switch (h)
            {
                case Hit.ParamsRow: return false;
                case Hit.Restore: return canRestore;
                case Hit.Install: return canInstall;
                case Hit.Overwrite: case Hit.Gfx: case Hit.Browse: return true;
                default: return false;
            }
        }

        // ------------------------------------------------------------------ animation
        void StartAnim() { if (!timer.Enabled) timer.Start(); }

        void Tick()
        {
            bool moving = false;
            moving |= Step(ref animOverwrite, overwrite ? 1f : 0f);
            moving |= Step(ref animGfx, gfxOn ? 1f : 0f);
            if (!moving) timer.Stop();
            Invalidate();
        }

        static bool Step(ref float v, float target)
        {
            if (Math.Abs(v - target) < 0.001f) { v = target; return false; }
            v += (target - v) * 0.35f;
            if (Math.Abs(v - target) < 0.01f) v = target;
            return true;
        }

        // ------------------------------------------------------------------ scrolling
        float MaxScroll()
        {
            float content = rows.Count * ListRowH, view = ListVisible * ListRowH;
            return Math.Max(0f, content - view);
        }

        void ClampScroll() { scroll = Math.Max(0f, Math.Min(MaxScroll(), scroll)); }

        RectangleF ListViewR()
        {
            return new RectangleF(ModesCard.X, ModesCard.Y + ListHead, ModesCard.Width, ListVisible * ListRowH);
        }

        RectangleF ThumbR()
        {
            float max = MaxScroll();
            if (max <= 0f) return RectangleF.Empty;
            RectangleF v = ListViewR();
            float track = v.Height - 8f;
            float content = rows.Count * ListRowH;
            float th = Math.Max(24f, track * (v.Height / content));
            float ty = v.Y + 4f + (track - th) * (scroll / max);
            return new RectangleF(v.Right - 9f, ty, 4f, th);
        }

        // ------------------------------------------------------------------ painting
        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void FillRR(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = RoundRect(r, rad)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void StrokeRR(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (GraphicsPath p = RoundRect(r, rad)) using (Pen pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
                                  (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        static Color Alpha(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B); }

        static void DrawText(Graphics g, string t, Font f, RectangleF r, Color c,
                             StringAlignment h = StringAlignment.Near, bool wrap = false,
                             StringTrimming trim = StringTrimming.EllipsisCharacter)
        {
            using (StringFormat fmt = new StringFormat(StringFormatFlags.NoClip | (wrap ? 0 : StringFormatFlags.NoWrap)))
            using (SolidBrush b = new SolidBrush(c))
            {
                fmt.Alignment = h; fmt.LineAlignment = StringAlignment.Center; fmt.Trimming = trim;
                g.DrawString(t, f, b, r, fmt);
            }
        }

        void DrawSwitch(Graphics g, RectangleF row, float t, bool enabled)
        {
            const float w = 40f, h = 22f;
            RectangleF tr = new RectangleF(row.Right - 16f - w, row.Y + (row.Height - h) / 2f, w, h);
            Color track = Lerp(TrackOff, Accent, t);
            if (!enabled) track = Alpha(track, 90);
            FillRR(g, tr, h / 2f, track);
            float k = h - 6f;
            float kx = tr.X + 3f + (w - k - 6f) * t;
            using (SolidBrush kb = new SolidBrush(enabled ? Knob : Alpha(Knob, 120)))
                g.FillEllipse(kb, kx, tr.Y + 3f, k, k);
        }

        void DrawButton(Graphics g, RectangleF r, string label, bool primary, bool enabled, bool hot, bool focused)
        {
            Color fill, stroke, text;
            if (primary)
            {
                fill = enabled ? Lerp(Accent, Color.FromArgb(255, 132, 80), hot ? 1f : 0f) : Alpha(Accent, 70);
                stroke = fill;
                text = enabled ? Color.White : Alpha(Color.White, 130);
            }
            else
            {
                fill = Lerp(Card, CardHover, enabled && hot ? 1f : 0f);
                stroke = Lerp(Border, Accent, enabled && hot ? 1f : 0f);
                text = enabled ? TextCol : Alpha(Sub, 130);
            }
            FillRR(g, r, 8f, fill);
            StrokeRR(g, r, 8f, stroke, 1f);
            DrawText(g, label, fSmall, r, text, StringAlignment.Center);
            if (focused) StrokeRR(g, Inflate(r, 3f), 10f, Alpha(Accent, 200), 1.6f);
        }

        static RectangleF Inflate(RectangleF r, float d) { return new RectangleF(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d); }

        RectangleF InstallRow(int i) { return new RectangleF(InstallCard.X, InstallCard.Y + i * RowH, InstallCard.Width, RowH); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(scale, scale);
            g.Clear(Bg);

            bool ok = game != null && game.Ok;

            // ---- header
            DrawText(g, "Speedometer Setup", fTitle, new RectangleF(Pad, 14f, 300f, 30f), TextCol);
            DrawText(g, "SPLIT/SECOND  -  DC BUILD  -  SPEED ELEMENT", fTiny, new RectangleF(Pad, 44f, 320f, 18f), Sub);
            FillRR(g, PillR, PillR.Height / 2f, Card);
            StrokeRR(g, PillR, PillR.Height / 2f, Border, 1f);
            using (SolidBrush db = new SolidBrush(ok ? Ok : Bad))
                g.FillEllipse(db, PillR.X + 12f, PillR.Y + (PillR.Height - 8f) / 2f, 8f, 8f);
            DrawText(g, ok ? "DC build detected" : "Not a DC build", fTiny,
                     new RectangleF(PillR.X + 28f, PillR.Y, PillR.Width - 36f, PillR.Height), TextCol);

            // ---- game folder
            DrawText(g, "GAME FOLDER", fSec, FolderTitleR, Sub);
            FillRR(g, FolderCard, 10f, Card);
            StrokeRR(g, FolderCard, 10f, Border, 1f);
            string path = game != null && game.Ok ? game.Root : "Select the game folder (next to SplitSecond.exe)";
            DrawText(g, path, fBody, new RectangleF(FolderCard.X + 16f, FolderCard.Y, FolderCard.Width - 16f - 14f - 88f - 12f, FolderCard.Height),
                     ok ? TextCol : Sub, StringAlignment.Near, false, StringTrimming.EllipsisPath);
            DrawButton(g, BrowseR, "Browse...", false, true, hover == Hit.Browse, kbd && focus == Hit.Browse);

            // ---- install options
            DrawText(g, "INSTALL", fSec, InstallTitleR, Sub);
            FillRR(g, InstallCard, 10f, Card);
            StrokeRR(g, InstallCard, 10f, Border, 1f);
            DrawOptionRow(g, 0, "Speed element in every game mode", "required", 1f, false, Hit.ParamsRow);
            DrawOptionRow(g, 1, "Overwrite existing positions", null, animOverwrite, true, Hit.Overwrite);
            DrawOptionRow(g, 2, "Add speed element to DialsInfo.gfx", null, animGfx, true, Hit.Gfx);

            // ---- game modes list
            DrawText(g, "GAME MODES", fSec, ModesTitleR, Sub);
            FillRR(g, ModesCard, 10f, Card);
            StrokeRR(g, ModesCard, 10f, Border, 1f);
            DrawList(g);

            // ---- footer
            using (Pen sp = new Pen(Border, 1f)) g.DrawLine(sp, 0f, FooterY, W, FooterY);
            string msg = message; Color col = messageColor;
            string hint = CurrentHint();
            if (hint != null) { msg = hint; col = Sub; }
            DrawText(g, msg, fSmall, HintR, col, StringAlignment.Near, true);
            DrawButton(g, RestoreBtnR, "Restore", false, canRestore, hover == Hit.Restore, kbd && focus == Hit.Restore);
            DrawButton(g, InstallBtnR, "Install", true, canInstall, hover == Hit.Install, kbd && focus == Hit.Install);
        }

        void DrawOptionRow(Graphics g, int i, string name, string tag, float t, bool enabled, Hit id)
        {
            RectangleF r = InstallRow(i);
            RectangleF rr = Inflate(r, 0f); rr.Inflate(-4f, -3f);
            if (enabled && hover == id) FillRR(g, rr, 7f, CardHover);
            if (i < 2)
                using (Pen sp = new Pen(Alpha(Border, 150), 1f)) g.DrawLine(sp, r.X + 14f, r.Bottom, r.Right - 14f, r.Bottom);
            DrawText(g, name, fBody, new RectangleF(r.X + 16f, r.Y, 300f, r.Height), enabled ? TextCol : Alpha(Sub, 190));
            if (tag != null)
            {
                RectangleF chip = new RectangleF(r.Right - 16f - 40f - 14f - 64f, r.Y + (r.Height - 22f) / 2f, 64f, 22f);
                FillRR(g, chip, 6f, Bg);
                DrawText(g, tag, fTiny, chip, Sub, StringAlignment.Center);
            }
            DrawSwitch(g, r, t, enabled);
            if (enabled && kbd && focus == id) StrokeRR(g, rr, 7f, Alpha(Accent, 200), 1.6f);
        }

        void DrawList(Graphics g)
        {
            RectangleF head = new RectangleF(ModesCard.X, ModesCard.Y, ModesCard.Width, ListHead);
            float x0 = ModesCard.X + 16f;
            DrawText(g, "Game mode", fTiny, new RectangleF(x0, head.Y, 120f, head.Height), Sub);
            DrawText(g, "Camera views", fTiny, new RectangleF(x0 + 128f, head.Y, 220f, head.Height), Sub);
            DrawText(g, "Status", fTiny, new RectangleF(x0 + 128f + 226f, head.Y, 100f, head.Height), Sub);
            using (Pen sp = new Pen(Alpha(Border, 150), 1f))
                g.DrawLine(sp, ModesCard.X + 14f, head.Bottom, ModesCard.Right - 14f, head.Bottom);

            RectangleF view = ListViewR();
            GraphicsState st = g.Save();
            g.SetClip(view);
            if (rows.Count == 0)
            {
                DrawText(g, "No game modes found.", fSmall, view, Sub, StringAlignment.Center);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                float y = view.Y + i * ListRowH - scroll;
                if (y + ListRowH < view.Y || y > view.Bottom) continue;
                ListRow row = rows[i];
                RectangleF rr = new RectangleF(view.X + 6f, y + 1f, view.Width - 12f, ListRowH - 2f);
                if (hover == Hit.ListRow && hoverRow == i) FillRR(g, rr, 6f, CardHover);
                DrawText(g, row.Name, fSmall, new RectangleF(x0, y, 124f, ListRowH), TextCol);
                DrawText(g, row.Sections, fTiny, new RectangleF(x0 + 128f, y, 222f, ListRowH), Sub);
                using (SolidBrush db = new SolidBrush(row.Dot))
                    g.FillEllipse(db, x0 + 128f + 226f, y + (ListRowH - 7f) / 2f, 7f, 7f);
                DrawText(g, row.Status, fTiny, new RectangleF(x0 + 128f + 226f + 14f, y, 104f, ListRowH),
                         row.Dot == Sub ? Sub : TextCol);
            }
            g.Restore(st);

            RectangleF th = ThumbR();
            if (!th.IsEmpty) FillRR(g, th, 2f, Alpha(Sub, dragging ? 200 : 110));
        }

        string CurrentHint()
        {
            switch (hover != Hit.None ? hover : (kbd ? focus : Hit.None))
            {
                case Hit.Browse: return "Choose the game folder (the one that contains SplitSecond.exe and Deferred).";
                case Hit.ParamsRow: return "Adds the speed readout to every game mode that has a camera view. Nothing the game ships is changed.";
                case Hit.Overwrite: return "Replace speed positions that are already in the files with the built-in ones. Off keeps what is there.";
                case Hit.Gfx: return "Adds the readout to the HUD movie. The original movie content is kept byte for byte.";
                case Hit.Restore: return canRestore ? "Put back the original files from their .bak copies." : "No .bak copies found - nothing to restore.";
                case Hit.Install: return canInstall ? "Write the changes. Originals are kept as .bak." : "Nothing to install.";
                case Hit.ListRow: return hoverRow >= 0 && hoverRow < rows.Count ? rows[hoverRow].Detail : null;
            }
            return null;
        }

        // ------------------------------------------------------------------ input
        Hit HitTest(float x, float y, out int row)
        {
            row = -1;
            if (BrowseR.Contains(x, y)) return Hit.Browse;
            if (RestoreBtnR.Contains(x, y)) return Hit.Restore;
            if (InstallBtnR.Contains(x, y)) return Hit.Install;
            if (InstallRow(0).Contains(x, y)) return Hit.ParamsRow;
            if (InstallRow(1).Contains(x, y)) return Hit.Overwrite;
            if (InstallRow(2).Contains(x, y)) return Hit.Gfx;
            RectangleF th = ThumbR();
            if (!th.IsEmpty && Inflate(th, 4f).Contains(x, y)) return Hit.Scrollbar;
            RectangleF v = ListViewR();
            if (v.Contains(x, y))
            {
                int i = (int)((y - v.Y + scroll) / ListRowH);
                if (i >= 0 && i < rows.Count) { row = i; return Hit.ListRow; }
            }
            return Hit.None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float x = e.X / scale, y = e.Y / scale;
            if (dragging)
            {
                RectangleF v = ListViewR();
                float track = v.Height - 8f, content = rows.Count * ListRowH;
                float th = Math.Max(24f, track * (v.Height / content));
                float range = track - th;
                if (range > 0f) scroll = dragScroll + (y - dragY) * (MaxScroll() / range);
                ClampScroll();
                Invalidate();
                return;
            }
            int row; Hit h = HitTest(x, y, out row);
            if (h != hover || row != hoverRow)
            {
                hover = h; hoverRow = row;
                bool hand = h == Hit.Browse || h == Hit.Overwrite || h == Hit.Gfx ||
                            (h == Hit.Restore && canRestore) || (h == Hit.Install && canInstall) || h == Hit.Scrollbar;
                Cursor = hand ? Cursors.Hand : Cursors.Default;
                kbd = false;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!dragging) { hover = Hit.None; hoverRow = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int row; Hit h = HitTest(e.X / scale, e.Y / scale, out row);
            if (h == Hit.Scrollbar)
            {
                dragging = true; dragY = e.Y / scale; dragScroll = scroll; Capture = true; Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; Invalidate(); return; }
            if (e.Button != MouseButtons.Left) return;
            int row; Hit h = HitTest(e.X / scale, e.Y / scale, out row);
            if (h != Hit.None && h != Hit.ListRow && h != Hit.Scrollbar && h != Hit.ParamsRow && IsEnabled(h))
            {
                focus = h;
                Activate(h);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (MaxScroll() <= 0f) return;
            scroll -= Math.Sign(e.Delta) * ListRowH * 2f;
            ClampScroll();
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Tab || keyData == (Keys.Tab | Keys.Shift))
            {
                int dir = keyData == Keys.Tab ? 1 : -1;
                int idx = Array.IndexOf(TabOrder, focus);
                for (int n = 0; n < TabOrder.Length; n++)
                {
                    idx = (idx + dir + TabOrder.Length) % TabOrder.Length;
                    if (IsEnabled(TabOrder[idx])) break;
                }
                focus = TabOrder[idx]; kbd = true; hover = Hit.None; Invalidate();
                return true;
            }
            if (keyData == Keys.Space || keyData == Keys.Enter)
            {
                kbd = true;
                if (IsEnabled(focus)) Activate(focus);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (fTitle != null) fTitle.Dispose();
                if (fBody != null) fBody.Dispose();
                if (fSmall != null) fSmall.Dispose();
                if (fTiny != null) fTiny.Dispose();
                if (fSec != null) fSec.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
