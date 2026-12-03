using System.Windows;

namespace HostsManage.Views.Dialogs;

public partial class HostsEntryDialog : Window
{
    public HostsEntryDialog()
    {
        InitializeComponent();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
