using System;
using System.Windows.Forms;

namespace IndustrialDataGridView.Demo
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
#if NET10_0_OR_GREATER
            // .NET 10 用源生成的初始化方法（同时套用项目里的 PerMonitorV2 设置）。
            ApplicationConfiguration.Initialize();
#else
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#endif
            Application.Run(new MainForm());
        }
    }
}
