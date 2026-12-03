using System.Windows;
using System.Windows.Media;

namespace HostsManage.Views.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText, string cancelText, bool danger)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;

        if (danger)
        {
            ConfirmButton.Style = (Style)FindResource("HmDangerButton");
            IconBox.Background = (Brush)FindResource("HmDangerBgBrush");
            IconText.Foreground = (Brush)FindResource("HmDangerBrush");
            IconText.Text = "\uE7BA";
        }
        else
        {
            ConfirmButton.Style = (Style)FindResource("HmPrimaryButton");
        }
    }

    public static bool Show(Window? owner, string title, string message, string confirmText, string cancelText, bool danger)
    {
        var dialog = new ConfirmDialog(title, message, confirmText, cancelText, danger);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
