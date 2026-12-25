using System;
using System.Windows;
using System.Windows.Threading;
using ZipKeeper.Helpers;
using ZipKeeper.Services;

namespace ZipKeeper
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            var command = StartupArgumentParser.Parse(e.Args);
            if (command.IsHeadless)
            {
                Shutdown(ExecuteShellRegistration(command.Action) ? 0 : 1);
                return;
            }

            var window = new MainWindow(command);
            MainWindow = window;
            window.Show();
        }

        private static bool ExecuteShellRegistration(StartupAction action)
        {
            try
            {
                var shell = new ShellIntegrationService();
                var exe = ShellIntegrationService.CurrentExecutablePath;
                switch (action)
                {
                    case StartupAction.RegisterAssociations:
                        shell.EnableAssociations(exe);
                        return true;
                    case StartupAction.UnregisterAssociations:
                        shell.DisableAssociations();
                        return true;
                    case StartupAction.RegisterContextMenu:
                        shell.EnableContextMenu(exe);
                        return true;
                    case StartupAction.UnregisterContextMenu:
                        shell.DisableContextMenu();
                        return true;
                    case StartupAction.RegisterShell:
                        shell.Apply(true, true, exe);
                        return true;
                    case StartupAction.UnregisterShell:
                        shell.Apply(false, false, exe);
                        return true;
                    default:
                        return false;
                }
            }
            catch
            {
                return false;
            }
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
