using System;
using System.IO;
using System.Windows;

namespace KtcMonitorControl
{
    public partial class App : Application
    {
        public App()
        {
            DispatcherUnhandledException += (s, e) =>
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gui.log"), $"[FATAL DISPATCHER] {e.Exception}\r\n");
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"), e.Exception.ToString());
                    MessageBox.Show("An error occurred while launching KtcMonitorControl:\n\n" + e.Exception.Message, "KTC Control Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
                Environment.Exit(1);
            };

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gui.log"), $"[FATAL DOMAIN] {e.ExceptionObject}\r\n");
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"), e.ExceptionObject?.ToString());
                }
                catch { }
            };
        }
    }
}
