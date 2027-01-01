using System;
using System.Windows;

namespace ViewSplit
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application app = new Application();
            Shell window = new Shell();
            if (args != null && args.Length > 0)
            {
                window.Loaded += delegate
                {
                    window.LoadFiles(args);
                };
            }
            app.Run(window);
        }
    }
}
