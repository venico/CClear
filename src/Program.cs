using System;
using System.Windows;
using System.Threading;

namespace CClear
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\CClear.CDriveCleaner", out first))
            {
                if (!first) { MessageBox.Show("清理工具已打开，请切换到已有窗口。","CClear"); return; }
                try
                {
                    var app=new Application();
                    app.Run(new Desktop(true).Window);
                }
                catch(Exception e)
                {
                    MessageBox.Show(e.GetBaseException().Message,"CClear 遇到问题",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
        }
    }
}
