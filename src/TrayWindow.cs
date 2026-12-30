using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CompactPcUsageBar
{
    internal class TrayWindow : Form
    {
        private const int ToolWindowStyle = 0x00000080;

        internal TrayWindow()
        {
            ShowInTaskbar = false;
        }

        protected static Icon LoadTrayIcon()
        {
            var icons = new IntPtr[1];
            if (ExtractIconEx(Application.ExecutablePath, 0, IntPtr.Zero, icons, 1) == 0 ||
                icons[0] == IntPtr.Zero) return null;

            try
            {
                using (var icon = Icon.FromHandle(icons[0])) return (Icon)icon.Clone();
            }
            finally { DestroyIcon(icons[0]); }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= ToolWindowStyle;
                return parameters;
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string file, int index, IntPtr large, [Out] IntPtr[] small, uint count);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}
