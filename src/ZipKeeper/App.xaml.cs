using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace ZipKeeper
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            var startupPath = e.Args.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("-", StringComparison.Ordinal));
            var window = new MainWindow(startupPath);
            MainWindow = window;
            window.Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            try
            {
                MessageBox.Show("程序遇到未处理的错误：\n\n" + e.Exception.Message, "ZipKeeper",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // Ignore failures while reporting an error.
            }
        }
    }
}
