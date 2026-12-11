using System;
using System.Windows.Forms;

namespace MftViewer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string file = args.Length > 0 ? args[0] : null;
            Application.Run(new MainForm(file));
        }
    }
}
