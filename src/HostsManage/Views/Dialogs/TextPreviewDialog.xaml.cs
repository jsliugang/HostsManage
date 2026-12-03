using System.Windows;

namespace HostsManage.Views.Dialogs;

public partial class TextPreviewDialog : Window
{
    public TextPreviewDialog(string title, string subtitle, string content)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        SubtitleText.Text = subtitle;
        ContentText.Text = content;
    }

    public static void Show(Window? owner, string title, string subtitle, string content)
    {
        var dialog = new TextPreviewDialog(title, subtitle, content);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(ContentText.Text))
        {
            Clipboard.SetText(ContentText.Text);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
