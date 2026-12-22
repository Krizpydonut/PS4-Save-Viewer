using System.Windows;
using PS4SaveViewer.App.Themes;

namespace PS4SaveViewer.App;

public partial class EditNoteDialog : Window
{
    public string NoteText { get; private set; } = string.Empty;

    public EditNoteDialog(string saveLabel, string currentNote)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        SaveLabelText.Text = saveLabel;
        NoteTextBox.Text = currentNote;
        NoteTextBox.SelectAll();
        NoteTextBox.Focus();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        NoteText = string.Empty;
        DialogResult = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        NoteText = NoteTextBox.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
