using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;

[assembly: AssemblyTitle("DriverFit")]
[assembly: AssemblyProduct("DriverFit")]
[assembly: AssemblyDescription("Shows which drivers in a folder fit this PC")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace DriverFit
{
    internal static class Program
    {
        /// <summary>DriverFit.exe ["folder to check"]</summary>
        [STAThread]
        private static void Main(string[] args)
        {
            MakeWindowsDialogsDark();
            Application app = new Application();
            MainWindow main = new MainWindow(args.Length > 0 ? args[0] : null);
            app.DispatcherUnhandledException += (sender, e) =>
            {
                main.ShowMessage("Something went wrong", e.Exception.Message);
                e.Handled = true;
            };
            app.Run(main.Window);
        }

        // Has no official name. Many programs use it, because nothing else makes the folder window dark.
        [DllImport("uxtheme.dll", EntryPoint = "#135")]
        private static extern int SetPreferredAppMode(int mode);

        private static void MakeWindowsDialogsDark()
        {
            const int AlwaysDark = 2;
            try { SetPreferredAppMode(AlwaysDark); }
            catch (EntryPointNotFoundException) { } // then that window stays light
        }
    }
}
