using System.Windows;

namespace HostsManage.Views.Dialogs;

public partial class BackupManagerDialog : Window
{
    public BackupManagerDialog()
    {
        InitializeComponent();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
