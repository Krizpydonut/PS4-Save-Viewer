using System.Windows;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;

namespace PS4SaveViewer.App;

public partial class BatchDeleteDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly IReadOnlyList<SaveItemViewModel> _targets;
    private bool _isDeleting;

    public int DeletedCount { get; private set; }
    public List<string> DeleteErrors { get; private set; } = new();

    public BatchDeleteDialog(
        MainViewModel vm,
        IReadOnlyList<SaveItemViewModel> targets,
        int excludedCount = 0)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _vm = vm;
        _targets = targets;
        SavesItemsControl.ItemsSource = targets;

        HeaderTitleText.Text = targets.Count == 1
            ? "Confirm Delete Save"
            : $"Permanently Delete {targets.Count} Saves?";
        HeaderSubtitleText.Text = $"The following {targets.Count} save(s) will be permanently deleted:";

        if (excludedCount > 0)
        {
            ExcludedNoteText.Text = $"Note: {excludedCount} internal PS4 HDD save(s) in your selection cannot be deleted safely over FTP and were excluded.";
            ExcludedNoteText.Visibility = Visibility.Visible;
        }

        DeleteButton.Content = targets.Count == 1 ? "Delete Save" : $"Delete {targets.Count} Saves";
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_isDeleting || _targets.Count == 0) return;

        _isDeleting = true;
        CancelButton.IsEnabled = false;
        DeleteButton.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;

        try
        {
            var progress = new Progress<string>(msg =>
            {
                StatusText.Text = msg;
                StatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            });

            var (deleted, errors) = await _vm.BatchDeleteSavesAsync(_targets, progress);
            DeletedCount = deleted;
            DeleteErrors = errors;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Delete failed: {ex.Message}";
            StatusText.Foreground = (Brush)FindResource("BadgeCnFg");
        }
        finally
        {
            _isDeleting = false;
            CancelButton.IsEnabled = true;
            DeleteButton.IsEnabled = true;
            BusyBar.Visibility = Visibility.Collapsed;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_isDeleting)
            DialogResult = false;
    }
}
