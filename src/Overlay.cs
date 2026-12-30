using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Compact PC Usage Bar")]
[assembly: System.Reflection.AssemblyDescription("Desktop hardware usage and fan speeds")]
[assembly: System.Reflection.AssemblyProduct("Compact PC Usage Bar")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace CompactPcUsageBar
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, @"Local\CompactPcUsageBar", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var overlay = new Overlay()) Application.Run(overlay);
            }
        }
    }

    public sealed class Preferences
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CompactPcUsageBar", "settings.json");

        public int? X { get; set; }
        public int? Y { get; set; }
        public bool Hidden { get; set; }

        public static Preferences Load()
        {
            try
            {
                return new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(SettingsPath))
                    ?? new Preferences();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new Preferences();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                File.WriteAllText(SettingsPath, new JavaScriptSerializer().Serialize(this));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class Overlay : TrayWindow
    {
        private static readonly Color Ink = Color.FromArgb(248, 249, 250);
        private static readonly Color LabelInk = Color.FromArgb(199, 199, 199);
        private static readonly Color Green = Color.FromArgb(91, 248, 116);
        private static readonly Color Yellow = Color.FromArgb(255, 221, 80);
        private static readonly Color Rose = Color.FromArgb(255, 102, 120);
        private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

        private readonly Preferences preferences = Preferences.Load();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 2000 };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        private readonly Font label = new Font("Segoe UI", 8.25f, FontStyle.Regular);
        private readonly Font bold = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        private readonly List<Part> parts = new List<Part>();
        private readonly double scale;
        private Telemetry telemetry;
        private Task<Sample> pending;
        private Sample current;
        private Form details;
        private ListView readings;
        private Point dragOffset;
        private bool pressed, dragging;

        public Overlay()
        {
            Text = "Compact PC Usage Bar";
            Name = "CompactPcUsageBar";
            AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            using (var graphics = Graphics.FromHwnd(IntPtr.Zero)) scale = graphics.DpiX / 96.0;
            RenderStrip();
            PositionOverlay();

            PopulateMenu(menu);
            ContextMenuStrip = menu;
            PopulateMenu(trayMenu);
            tray.Icon = Icon;
            tray.Text = Text;
            tray.ContextMenuStrip = trayMenu;
            tray.DoubleClick += (sender, args) => SetHidden(false);
            timer.Tick += async (sender, args) => await RefreshReadings();
            Shown += async (sender, args) =>
            {
                tray.Visible = true;
                if (preferences.Hidden) Hide();
                timer.Start();
                await RefreshReadings();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        private void PopulateMenu(ContextMenuStrip target)
        {
            var show = new ToolStripMenuItem("Show overlay", null, (sender, args) => SetHidden(false));
            var hide = new ToolStripMenuItem("Hide to tray", null, (sender, args) => SetHidden(true));
            target.Items.Add("Hardware details", null, (sender, args) => ShowDetails());
            target.Items.Add(show);
            target.Items.Add(hide);
            target.Items.Add(new ToolStripSeparator());
            target.Items.Add("Exit", null, (sender, args) => Close());
            target.Opening += (sender, args) =>
            {
                show.Visible = !Visible;
                hide.Visible = Visible;
            };
        }

        private void SetHidden(bool hidden)
        {
            preferences.Hidden = hidden;
            preferences.Save();
            if (hidden)
            {
                if (details != null) details.Close();
                Hide();
            }
            else
            {
                KeepOnScreen(false);
                Show();
            }
        }

        private async Task RefreshReadings()
        {
            if (pending != null) return;
            pending = Task.Run(() =>
            {
                if (telemetry == null) telemetry = new Telemetry();
                return telemetry.Read();
            });
            try
            {
                var sample = await pending;
                if (IsDisposed || Disposing) return;
                current = sample;
                RenderStrip();
                UpdateDetails();
            }
            catch (Exception exception)
            {
                Trace.WriteLine(exception);
                if (IsDisposed || Disposing) return;
                current = new Sample { BoardStatus = "Hardware readings unavailable. Retrying." };
                RenderStrip();
                UpdateDetails();
            }
            finally { pending = null; }
        }

        internal void RenderStrip()
        {
            var sample = current ?? new Sample();
            parts.Clear();
            int left = Pixels(5);
            AddMetric(ref left, "CPU", sample.Cpu);
            AddMetric(ref left, "RAM", sample.Ram);
            AddMetric(ref left, "GPU", sample.Gpu);
            AddMetric(ref left, "Disk", sample.Disk);

            Fan cpu = sample.Fans.FirstOrDefault(fan => fan.Name == "CPU fan");
            var nzxt = sample.Fans.Where(fan => fan.Group == FanGroup.Nzxt).ToArray();
            AddPart(ref left, "  |  CPU fan ", LabelInk, label);
            AddFan(ref left, cpu);
            AddPart(ref left, "  NZXT ", LabelInk, label);
            for (int index = 0; index < Math.Max(3, nzxt.Length); index++)
            {
                if (index > 0) AddPart(ref left, "/", LabelInk, label);
                AddFan(ref left, index < nzxt.Length ? nzxt[index] : null);
            }

            var gpu = sample.Fans.Where(fan => fan.Group == FanGroup.Gpu).ToArray();
            AddPart(ref left, "  GPU fan ", LabelInk, label);
            for (int index = 0; index < Math.Max(1, gpu.Length); index++)
            {
                if (index > 0) AddPart(ref left, "/", LabelInk, label);
                AddFan(ref left, index < gpu.Length ? gpu[index] : null);
            }

            AccessibleDescription = "CPU " + DetailPercent(sample.Cpu) + ", RAM " + DetailPercent(sample.Ram) +
                ", GPU " + DetailPercent(sample.Gpu) + ", disk " + DetailPercent(sample.Disk) + ". " +
                String.Join(", ", sample.Fans.Select(fan => fan.Name + " " + fan.Value));
            int oldRight = Right;
            bool atRight = Visible && oldRight == Screen.FromRectangle(Bounds).WorkingArea.Right;
            ClientSize = new Size(left + Pixels(5), Pixels(19));
            if (atRight) Left = oldRight - Width;
            if (Visible && !dragging) KeepOnScreen(false);
            Invalidate();
        }

        private void AddMetric(ref int left, string name, int? percent)
        {
            AddPart(ref left, name + " ", LabelInk, label);
            Color color = !percent.HasValue ? LabelInk : percent >= 90 ? Rose : percent >= 75 ? Yellow : Green;
            AddPart(ref left, Percent(percent), color, bold, "100%");
            left += Pixels(5);
        }

        private void AddFan(ref int left, Fan fan)
        {
            bool available = fan != null && fan.Speed.HasValue;
            string unit = fan == null ? "RPM" : fan.Unit;
            string value = !available ? "·" : fan.Speed.Value.ToString(CultureInfo.CurrentCulture) + (unit == "%" ? "%" : "");
            AddPart(ref left, value, available ? Ink : LabelInk, bold, unit == "%" ? "100%" : "0000");
        }

        private void AddPart(ref int left, string text, Color color, Font font, string typical = null)
        {
            int width = TextRenderer.MeasureText(text, font, Size.Empty, TextFlags).Width;
            if (typical != null)
                width = Math.Max(width, TextRenderer.MeasureText(typical, font, Size.Empty, TextFlags).Width);
            parts.Add(new Part { Text = text, Left = left, Width = width, Color = color, Font = font });
            left += width;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            foreach (var part in parts)
            {
                var bounds = new Rectangle(part.Left, 0, part.Width, ClientSize.Height);
                TextRenderer.DrawText(e.Graphics, part.Text, part.Font, bounds, part.Color, TextFlags);
            }
        }

        private void ShowDetails()
        {
            if (details != null)
            {
                details.Activate();
                return;
            }

            details = new Form
            {
                Text = "PC usage and fans", Icon = Icon, TopMost = true,
                StartPosition = FormStartPosition.Manual, MaximizeBox = false, MinimizeBox = false,
                ClientSize = new Size(Pixels(430), Pixels(345)),
                MinimumSize = new Size(Pixels(330), Pixels(240)),
                ShowInTaskbar = true
            };
            readings = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
                LabelWrap = false, MultiSelect = false, BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(22, 22, 22), ForeColor = Ink, Font = label,
                AccessibleName = "Live hardware readings"
            };
            readings.Columns.Add("Sensor", Pixels(235));
            readings.Columns.Add("Reading", Pixels(180));
            details.Controls.Add(readings);
            details.KeyPreview = true;
            details.KeyDown += (sender, args) => { if (args.KeyCode == Keys.Escape) details.Close(); };
            details.FormClosed += (sender, args) => { details = null; readings = null; };
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            details.Location = new Point(
                Math.Max(area.Left, Math.Min(Left, area.Right - details.Width)),
                Math.Max(area.Top, Math.Min(Top - details.Height - Pixels(4), area.Bottom - details.Height)));
            UpdateDetails();
            details.Show();
        }

        private void UpdateDetails()
        {
            if (readings == null) return;
            var rows = new List<string[]>();
            var sample = current;
            if (sample == null)
                rows.Add(new[] { "Reading hardware", "" });
            else
            {
                rows.Add(new[] { "CPU usage", DetailPercent(sample.Cpu) });
                rows.Add(new[] { "RAM used", Capacity(sample.Ram, sample.UsedRam, sample.TotalRam) });
                rows.Add(new[] { sample.GpuName ?? "GPU usage", DetailPercent(sample.Gpu) });
                rows.Add(new[] { "Disk space used", Capacity(sample.Disk, (ulong)sample.UsedDisk, (ulong)sample.TotalDisk) });
                if (sample.ReadRate.HasValue || sample.WriteRate.HasValue)
                    rows.Add(new[] { "Disk read / write", Rate(sample.ReadRate) + " / " + Rate(sample.WriteRate) });
                foreach (var disk in sample.Disks)
                    rows.Add(new[] { disk.Name, Bytes((ulong)disk.Used) + " / " + Bytes((ulong)disk.Total) });
                foreach (var fan in sample.Fans) rows.Add(new[] { fan.Name, fan.Value });
                if (sample.BoardStatus != null) rows.Add(new[] { sample.BoardStatus, "" });
                if (sample.NzxtStatus != null)
                    rows.Add(new[] { sample.NzxtStatus, "" });
            }
            readings.BeginUpdate();
            try
            {
                if (readings.Items.Count == rows.Count)
                {
                    for (int index = 0; index < rows.Count; index++)
                    {
                        if (readings.Items[index].Text != rows[index][0]) readings.Items[index].Text = rows[index][0];
                        if (readings.Items[index].SubItems[1].Text != rows[index][1])
                            readings.Items[index].SubItems[1].Text = rows[index][1];
                    }
                }
                else
                {
                    readings.Items.Clear();
                    readings.Items.AddRange(rows.Select(row => new ListViewItem(row)).ToArray());
                }
            }
            finally { readings.EndUpdate(); }
        }

        private static string Percent(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.CurrentCulture) + "%" : "·";
        }

        private static string DetailPercent(int? value)
        {
            return value.HasValue ? Percent(value) : "Unavailable";
        }

        private static string Capacity(int? percent, ulong used, ulong total)
        {
            return total == 0 ? "Unavailable" : Bytes(used) + " / " + Bytes(total) + " (" + Percent(percent) + ")";
        }

        private static string Bytes(ulong bytes)
        {
            const double gib = 1024.0 * 1024 * 1024;
            if (bytes >= 1024 * gib) return (bytes / (1024 * gib)).ToString("0.##") + " TiB";
            return (bytes / gib).ToString("0.#") + " GiB";
        }

        private static string Rate(double? rate)
        {
            return rate.HasValue ? (rate.Value / (1024 * 1024)).ToString("0.##") + " MiB/s" : "Unavailable";
        }

        private void PositionOverlay()
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(preferences.X ?? area.Right - Width, preferences.Y ?? area.Bottom - Height - Pixels(4));
            KeepOnScreen(false);
        }

        private void KeepOnScreen(bool snap)
        {
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            int edge = snap ? Pixels(12) : 0;
            Location = new Point(EdgePosition(Left, area.Left, area.Right - Width, edge),
                EdgePosition(Top, area.Top, area.Bottom - Height, edge));
        }

        private static int EdgePosition(int position, int minimum, int maximum, int edge)
        {
            if (position <= minimum + edge) return minimum;
            if (position >= maximum - edge) return Math.Max(minimum, maximum);
            return position;
        }

        private int Pixels(int pixels)
        {
            return (int)Math.Round(pixels * scale);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragOffset = e.Location;
            pressed = true;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed) return;
            var threshold = SystemInformation.DragSize;
            if (!dragging && Math.Abs(e.X - dragOffset.X) * 2 < threshold.Width &&
                Math.Abs(e.Y - dragOffset.Y) * 2 < threshold.Height) return;
            dragging = true;
            var pointer = Cursor.Position;
            Location = new Point(pointer.X - dragOffset.X, pointer.Y - dragOffset.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !pressed) return;
            bool moved = dragging;
            pressed = dragging = false;
            Capture = false;
            if (moved)
            {
                KeepOnScreen(true);
                preferences.X = Left;
                preferences.Y = Top;
                preferences.Save();
            }
            else if (ClientRectangle.Contains(e.Location)) ShowDetails();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) pressed = dragging = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (pending == null)
                {
                    if (telemetry != null) telemetry.Dispose();
                }
                else
                    pending.ContinueWith(task => { if (telemetry != null) telemetry.Dispose(); }, TaskScheduler.Default);
                tray.Dispose();
                menu.Dispose();
                trayMenu.Dispose();
                if (details != null) details.Dispose();
                if (Icon != null) Icon.Dispose();
                label.Dispose();
                bold.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class Part
        {
            public string Text;
            public int Left, Width;
            public Color Color;
            public Font Font;
        }
    }
}
