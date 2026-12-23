using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Models;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public partial class SendToPs4Dialog : Window
{
    private readonly string _localSaveFolder;
    private readonly SaveItemViewModel? _incomingSave;
    private readonly SaveItemViewModel _resolvedIncoming;
    private readonly TitleLookupService _lookup;
    private bool _isUploading;

    public string UploadedRemotePath { get; private set; } = string.Empty;

    public SendToPs4Dialog(
        string displayTitle,
        string localSaveFolder,
        string defaultFolderName,
        SaveItemViewModel? incomingSave = null,
        TitleLookupService? lookup = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _localSaveFolder = localSaveFolder;
        _incomingSave = incomingSave;
        _lookup = lookup ?? new TitleLookupService();

        string initialFolder = Ps4FtpService.SanitizeRemoteFolderName(
            !string.IsNullOrWhiteSpace(defaultFolderName)
                ? defaultFolderName
                : Path.GetFileName(localSaveFolder));

        _resolvedIncoming = ResolveIncomingViewModel(initialFolder, displayTitle);
        SavePreviewCard.DataContext = _resolvedIncoming;
        SaveFileCountText.Text = $"{_resolvedIncoming.Files.Count} file(s)";

        if (!string.IsNullOrWhiteSpace(ThemeManager.LastPs4Host))
            IpTextBox.Text = ThemeManager.LastPs4Host;

        PortTextBox.Text = ThemeManager.LastPs4Port > 0 ? ThemeManager.LastPs4Port.ToString() : "2121";
        FolderNameTextBox.Text = initialFolder;

        ValidateInputs();
        Loaded += SendToPs4Dialog_Loaded;
        if (string.IsNullOrWhiteSpace(IpTextBox.Text))
            IpTextBox.Focus();
        else
            FolderNameTextBox.Focus();
    }

    private async void SendToPs4Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_resolvedIncoming.HasIcon || _resolvedIncoming.RegionCode is "MULTI" or "UNKNOWN")
        {
            string? titleId = TitleRegionResolver.NormalizeTitleId(_resolvedIncoming.TitleId);
            if (titleId is null) return;

            try
            {
                var meta = await _lookup.LookupOnlineAsync(titleId, forceRefresh: false);
                TitleLookupService.ApplyMetadataToSave(_resolvedIncoming.Model, meta);
                _resolvedIncoming.RefreshMetadataBindings();
            }
            catch
            {
                // Keep local metadata if offline
            }
        }
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        ValidateInputs();
    }

    private bool ValidateInputs()
    {
        if (!IsLoaded && SendButton is null) return false;

        string safeName = Ps4FtpService.SanitizeRemoteFolderName(FolderNameTextBox.Text);
        RemotePathPreviewText.Text = $"Destination: {Ps4FtpService.FakeUsbApolloRoot}/{safeName}";

        bool validIp = !string.IsNullOrWhiteSpace(IpTextBox.Text) &&
                       (IPAddress.TryParse(IpTextBox.Text.Trim(), out _) || Uri.CheckHostName(IpTextBox.Text.Trim()) != UriHostNameType.Unknown);
        bool validPort = int.TryParse(PortTextBox.Text.Trim(), out int p) && p is >= 1 and <= 65535;
        bool validFolder = !string.IsNullOrWhiteSpace(FolderNameTextBox.Text);

        bool ok = !_isUploading && validIp && validPort && validFolder;
        SendButton.IsEnabled = ok;
        return ok;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInputs()) return;

        string host = IpTextBox.Text.Trim();
        int port = int.Parse(PortTextBox.Text.Trim());
        string folderName = Ps4FtpService.SanitizeRemoteFolderName(FolderNameTextBox.Text);
        ThemeManager.SavePs4Connection(host, port);

        SetBusy(true, $"Checking {Ps4FtpService.FakeUsbApolloRoot}/{folderName} on PS4...");

        try
        {
            var conflicts = await Ps4FtpService.InspectFakeUsbConflictsAsync(host, port, new[] { folderName }, _lookup);
            bool overwrite = false;
            if (conflicts.TryGetValue(folderName, out var existingSave))
            {
                SetBusy(false);
                var conflict = new OverwriteConflictItem(
                    _resolvedIncoming,
                    new SaveItemViewModel(existingSave),
                    folderName,
                    isCompact: false);

                var conflictDialog = new OverwriteConflictDialog(new[] { conflict }, allowSkipExisting: false)
                {
                    Owner = this
                };

                if (conflictDialog.ShowDialog() != true || conflictDialog.Decision != OverwriteDecision.OverwriteAll)
                {
                    SetStatus("Choose a different folder name or click Send again to overwrite.", isError: false);
                    FolderNameTextBox.Focus();
                    FolderNameTextBox.SelectAll();
                    return;
                }

                overwrite = true;
                SetBusy(true, $"Replacing {folderName} on PS4...");
            }

            var progress = new Progress<string>(msg => SetStatus(msg, isError: false));
            UploadedRemotePath = await Ps4FtpService.UploadDecryptedSaveToFakeUsbAsync(
                host,
                port,
                _localSaveFolder,
                folderName,
                overwriteExisting: overwrite,
                progress: progress);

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

    private SaveItemViewModel ResolveIncomingViewModel(string folderName, string? fallbackTitle = null)
    {
        if (_incomingSave is not null)
            return _incomingSave;

        var scanned = new SaveScannerService(_lookup)
            .ScanPaths(new[] { _localSaveFolder })
            .FirstOrDefault(s => s.Format == SaveFormat.Decrypted);
        if (scanned is not null)
            return new SaveItemViewModel(scanned);

        return new SaveItemViewModel(new SaveItem
        {
            Id = $"LOCAL:{_localSaveFolder}",
            Format = SaveFormat.Decrypted,
            SavePath = _localSaveFolder,
            TitleId = TitleRegionResolver.NormalizeTitleId(folderName) ?? "UNKNOWN",
            GameName = string.IsNullOrWhiteSpace(fallbackTitle) ? folderName : fallbackTitle,
            SaveDirectoryName = folderName,
            LastModifiedUtc = Directory.Exists(_localSaveFolder) ? Directory.GetLastWriteTimeUtc(_localSaveFolder) : DateTime.UtcNow
        });
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_isUploading) return;
        DialogResult = false;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _isUploading = busy;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        IpTextBox.IsEnabled = !busy;
        PortTextBox.IsEnabled = !busy;
        FolderNameTextBox.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        ValidateInputs();

        if (!string.IsNullOrEmpty(message))
            SetStatus(message, isError: false);
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText.Text = text;
        string key = isError ? "BadgeCnFg" : "TextSecondaryBrush";
        StatusText.Foreground = Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
