using System.Windows;

namespace HostsManage.Views.Dialogs;

public partial class NginxSiteDialog : Window
{
    public NginxSiteDialog()
    {
        InitializeComponent();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
