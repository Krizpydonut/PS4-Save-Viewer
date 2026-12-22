using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public sealed record BatchSendPreviewItem(
    SaveItemViewModel Save,
    string TargetFolderName,
    bool IsCompact)
{
    public string TargetFolderLabel => $"→ {TargetFolderName}";
    public string CompactTitleLine => string.IsNullOrWhiteSpace(Save.Subtitle)
        ? Save.GameName
        : $"{Save.GameName} — {Save.Subtitle}";
}

public partial class BatchSendPs4Dialog : Window
{
    private readonly MainViewModel _vm;
    private readonly IReadOnlyList<SaveItemViewModel> _targets;
    private bool _isUploading;

    public int UploadedCount { get; private set; }
    public int SkippedCount { get; private set; }
    public List<string> UploadErrors { get; private set; } = new();

    public BatchSendPs4Dialog(
        MainViewModel vm,
        IReadOnlyList<SaveItemViewModel> targets,
        int excludedCount = 0)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _vm = vm;
        _targets = targets;

        bool isCompact = targets.Count > 1;
        var folderMap = MainViewModel.BuildUniqueBatchFolderMap(targets);
        SavesItemsControl.ItemsSource = targets
            .Select(s => new BatchSendPreviewItem(s, folderMap[s.Id], isCompact))
            .ToList();

        HeaderTitleText.Text = targets.Count == 1
            ? "Confirm Send to PS4"
            : $"Confirm Send {targets.Count} Saves to PS4";

        HeaderSubtitleText.Text = $"The following {targets.Count} decrypted save(s) will be uploaded to {Ps4FtpService.FakeUsbApolloRoot}/ on your PS4:";

        if (excludedCount > 0)
        {
            ExcludedNoteText.Text = $"Note: {excludedCount} non-decrypted or remote save(s) in your selection cannot be sent to Fake USB and were excluded.";
            ExcludedNoteText.Visibility = Visibility.Visible;
        }

        SendButton.Content = targets.Count == 1 ? "Send 1 Save" : $"Send {targets.Count} Saves";

        if (!string.IsNullOrWhiteSpace(ThemeManager.LastPs4Host))
            IpTextBox.Text = ThemeManager.LastPs4Host;

        PortTextBox.Text = ThemeManager.LastPs4Port > 0 ? ThemeManager.LastPs4Port.ToString() : "2121";

        ValidateInputs();
        if (string.IsNullOrWhiteSpace(IpTextBox.Text))
            IpTextBox.Focus();
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        ValidateInputs();
    }

    private bool ValidateInputs()
    {
        if (!IsLoaded && SendButton is null) return false;

        bool validIp = !string.IsNullOrWhiteSpace(IpTextBox.Text) &&
                       (IPAddress.TryParse(IpTextBox.Text.Trim(), out _) || Uri.CheckHostName(IpTextBox.Text.Trim()) != UriHostNameType.Unknown);
        bool validPort = int.TryParse(PortTextBox.Text.Trim(), out int p) && p is >= 1 and <= 65535;

        bool ok = !_isUploading && _targets.Count > 0 && validIp && validPort;
        SendButton.IsEnabled = ok;
        return ok;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInputs()) return;

        string host = IpTextBox.Text.Trim();
        int port = int.Parse(PortTextBox.Text.Trim());
        ThemeManager.SavePs4Connection(host, port);

        SetBusy(true, $"Checking {host}:{port} for existing saves on PS4 Fake USB...");

        try
        {
            var folderMap = MainViewModel.BuildUniqueBatchFolderMap(_targets);
            var conflicts = await _vm.InspectFakeUsbConflictsAsync(host, port, folderMap.Values);

            bool overwrite = false;
            if (conflicts.Count > 0)
            {
                var conflictItems = _targets
                    .Where(t => conflicts.ContainsKey(folderMap[t.Id]))
                    .Select(t =>
                    {
                        string folder = folderMap[t.Id];
                        return new OverwriteConflictItem(t, conflicts[folder], folder, isCompact: false);
                    })
                    .ToList();

                bool compactConflicts = conflictItems.Count > 1;
                if (compactConflicts)
                {
                    conflictItems = conflictItems
                        .Select(c => new OverwriteConflictItem(c.Incoming, c.Existing, c.TargetFolderName, isCompact: true))
                        .ToList();
                }

                SetBusy(false, $"{conflictItems.Count} matching save(s) already exist on PS4 Fake USB.");

                var conflictDialog = new OverwriteConflictDialog(conflictItems, allowSkipExisting: true)
                {
                    Owner = this
                };

                if (conflictDialog.ShowDialog() != true || conflictDialog.Decision == OverwriteDecision.Cancel)
                {
                    SetStatus("Upload cancelled.", isError: false);
                    return;
                }

                overwrite = conflictDialog.Decision == OverwriteDecision.OverwriteAll;
                SetBusy(true, overwrite ? "Replacing existing saves and uploading..." : "Uploading non-conflicting saves...");
            }

            var progress = new Progress<string>(msg => SetStatus(msg, isError: false));
            var (uploaded, skipped, errors) = await _vm.BatchUploadDecryptedSavesToFakeUsbAsync(
                _targets, host, port, overwrite, progress);

            UploadedCount = uploaded;
            SkippedCount = skipped;
            UploadErrors = errors;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            SetStatus($"Upload failed: {ex.Message}", isError: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_isUploading)
            DialogResult = false;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _isUploading = busy;
        IpTextBox.IsEnabled = !busy;
        PortTextBox.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ValidateInputs();
        if (status is not null)
            SetStatus(status, isError: false);
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText.Text = text;
        StatusText.Foreground = isError
            ? (Brush)FindResource("BadgeCnFg")
            : (Brush)FindResource("TextSecondaryBrush");
    }
}
