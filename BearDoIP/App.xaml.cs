using System.Windows;

namespace BearDoIP;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Never crash in front of the customer: show the error and keep the session alive.
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "Bear DoIP – eroare", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        base.OnStartup(e);
    }
}
