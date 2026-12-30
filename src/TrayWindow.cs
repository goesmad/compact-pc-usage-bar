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

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= ToolWindowStyle;
                return parameters;
            }
        }
    }
}
