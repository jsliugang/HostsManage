using System.Windows;
using System.Windows.Controls;
using HostsManage.ViewModels;

namespace HostsManage.Views;

public partial class NotesView : UserControl
{
    public NotesView()
    {
        InitializeComponent();
    }

    private NotesViewModel? ViewModel => DataContext as NotesViewModel;

    private void NotesTree_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (ViewModel is not null && e.NewValue is NoteTreeNode node)
        {
            ViewModel.SelectNode(node);
        }
    }

    private void Bold_OnClick(object sender, RoutedEventArgs e) => WrapSelection("**", "**", "粗体文字");

    private void Italic_OnClick(object sender, RoutedEventArgs e) => WrapSelection("*", "*", "斜体文字");

    private void InlineCode_OnClick(object sender, RoutedEventArgs e) => WrapSelection("`", "`", "代码");

    private void Link_OnClick(object sender, RoutedEventArgs e) => WrapSelection("[", "](https://)", "链接文字");

    private void Heading_OnClick(object sender, RoutedEventArgs e) => PrefixCurrentLine("## ");

    private void List_OnClick(object sender, RoutedEventArgs e) => PrefixCurrentLine("- ");

    private void Quote_OnClick(object sender, RoutedEventArgs e) => PrefixCurrentLine("> ");

    private void CodeBlock_OnClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || !ViewModel.HasNoteSelection)
        {
            return;
        }

        var text = EditorTextBox.Text ?? string.Empty;
        var start = EditorTextBox.SelectionStart;
        var length = EditorTextBox.SelectionLength;
        var selected = length > 0 ? text.Substring(start, length) : "代码";
        var replacement = $"```\n{selected}\n```";
        var newText = text.Remove(start, length).Insert(start, replacement);
        ViewModel.NoteContent = newText;
        EditorTextBox.Text = newText;
        EditorTextBox.SelectionStart = start + 4;
        EditorTextBox.SelectionLength = selected.Length;
        EditorTextBox.Focus();
    }

    private void WrapSelection(string prefix, string suffix, string placeholder)
    {
        if (ViewModel is null || !ViewModel.HasNoteSelection)
        {
            return;
        }

        var text = EditorTextBox.Text ?? string.Empty;
        var start = EditorTextBox.SelectionStart;
        var length = EditorTextBox.SelectionLength;
        var selected = length > 0 ? text.Substring(start, length) : placeholder;
        var replacement = prefix + selected + suffix;
        var newText = text.Remove(start, length).Insert(start, replacement);
        ViewModel.NoteContent = newText;
        EditorTextBox.Text = newText;
        EditorTextBox.SelectionStart = start + prefix.Length;
        EditorTextBox.SelectionLength = selected.Length;
        EditorTextBox.Focus();
    }

    private void PrefixCurrentLine(string prefix)
    {
        if (ViewModel is null || !ViewModel.HasNoteSelection)
        {
            return;
        }

        var text = EditorTextBox.Text ?? string.Empty;
        var caret = EditorTextBox.SelectionStart;
        var lineStart = caret <= 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var newText = text.Insert(lineStart, prefix);
        ViewModel.NoteContent = newText;
        EditorTextBox.Text = newText;
        EditorTextBox.SelectionStart = caret + prefix.Length;
        EditorTextBox.SelectionLength = 0;
        EditorTextBox.Focus();
    }
}
