using System.Windows;
using HostsManage.ViewModels;

namespace HostsManage.Views.Dialogs;

public partial class CertificateEditorDialog : Window
{
    public CertificateEditorDialog()
    {
        InitializeComponent();
    }

    private CertificateEditorViewModel? ViewModel => DataContext as CertificateEditorViewModel;

    private void CloudflareToken_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.CloudflareToken = CloudflareTokenBox.Password;
        }
    }

    private void AliyunSecret_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.AliyunApiSecret = AliyunSecretBox.Password;
        }
    }

    private void TencentKey_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.TencentApiKey = TencentKeyBox.Password;
        }
    }

    private void HuaweiAk_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.HuaweiAccessKey = HuaweiAkBox.Password;
        }
    }

    private void HuaweiSk_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.HuaweiSecretKey = HuaweiSkBox.Password;
        }
    }

    private void GoDaddySecret_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.GoDaddyApiSecret = GoDaddySecretBox.Password;
        }
    }
}
