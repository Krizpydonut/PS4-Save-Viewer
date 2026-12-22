using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public partial class SendToPs4Dialog : Window
{
    private readonly string _localSaveFolder;
    private bool _isUploading;

    public string UploadedRemotePath { get; private set; } = string.Empty;

    public SendToPs4Dialog(string displayTitle, string localSaveFolder, string defaultFolderName)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _localSaveFolder = localSaveFolder;
        SaveSummaryText.Text = $"Save: {displayTitle}";

        if (!string.IsNullOrWhiteSpace(ThemeManager.LastPs4Host))
            IpTextBox.Text = ThemeManager.LastPs4Host;

        PortTextBox.Text = ThemeManager.LastPs4Port > 0 ? ThemeManager.LastPs4Port.ToString() : "2121";
        FolderNameTextBox.Text = Ps4FtpService.SanitizeRemoteFolderName(
            !string.IsNullOrWhiteSpace(defaultFolderName)
                ? defaultFolderName
                : Path.GetFileName(localSaveFolder));

        ValidateInputs();
        if (string.IsNullOrWhiteSpace(IpTextBox.Text))
            IpTextBox.Focus();
        else
            FolderNameTextBox.Focus();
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
            bool exists = await Ps4FtpService.FakeUsbFolderExistsAsync(host, port, folderName);
            bool overwrite = false;
            if (exists)
            {
                SetBusy(false);
                var choice = MessageBox.Show(
                    this,
                    $"A folder named '{folderName}' already exists in {Ps4FtpService.FakeUsbApolloRoot}/.\n\nClick Yes to overwrite it cleanly (replaces old files), or No to choose a different folder name.",
                    "Save Already Exists in Fake USB",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (choice != MessageBoxResult.Yes)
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
