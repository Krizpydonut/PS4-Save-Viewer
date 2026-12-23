using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public partial class DecryptPs4SaveDialog : Window
{
    private readonly SaveItemViewModel _save;
    private CancellationTokenSource? _cts;
    private bool _isRunning;

    public DecryptTransferResult? Result { get; private set; }
    public bool ShouldLoadIntoViewer => LoadIntoViewerCheckBox.IsChecked == true;

    public DecryptPs4SaveDialog(SaveItemViewModel save)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _save = save;
        SaveCardBorder.DataContext = save;

        BinPortTextBox.Text = ThemeManager.LastBinLoaderPort > 0
            ? ThemeManager.LastBinLoaderPort.ToString()
            : Ps4FtpService.DefaultBinLoaderPort.ToString();

        string defaultDest = !string.IsNullOrWhiteSpace(ThemeManager.LastDecryptOutputDir)
            ? ThemeManager.LastDecryptOutputDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS4 Decrypted Saves");
        DestinationTextBox.Text = defaultDest;

        ValidateInputs();
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        ValidateInputs();
    }

    private bool ValidateInputs()
    {
        if (!IsLoaded && StartButton is null) return false;

        bool validPort = int.TryParse(BinPortTextBox.Text.Trim(), out int port) && port is >= 1 and <= 65535;
        bool validDest = !string.IsNullOrWhiteSpace(DestinationTextBox.Text);
        bool ok = !_isRunning && validPort && validDest;
        StartButton.IsEnabled = ok;
        return ok;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose destination folder on your PC for decrypted saves"
        };

        if (Directory.Exists(DestinationTextBox.Text.Trim()))
            dialog.InitialDirectory = DestinationTextBox.Text.Trim();

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            DestinationTextBox.Text = dialog.FolderName;
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInputs()) return;

        int binPort = int.Parse(BinPortTextBox.Text.Trim());
        string destRoot = DestinationTextBox.Text.Trim();
        bool cleanupRemote = CleanupRemoteCheckBox.IsChecked == true;
        ThemeManager.SaveDecryptPreferences(binPort, destRoot);

        byte[] payloadBytes;
        try
        {
            payloadBytes = LoadEmbeddedPayload();
        }
        catch (Exception ex)
        {
            SetStatus($"Could not load embedded decryption payload: {ex.Message}", isError: true);
            return;
        }

        _cts = new CancellationTokenSource();
        SetRunning(true, "Preparing decryption job on PS4...");

        try
        {
            var progress = new Progress<string>(msg => SetStatus(msg, isError: false));
            Result = await Ps4FtpService.DecryptAndDownloadHddSaveAsync(
                _save.Model,
                payloadBytes,
                destRoot,
                binPort,
                cleanupRemote,
                progress,
                _cts.Token);

            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            SetStatus("Decryption cancelled.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Decryption failed: {ex.Message}", isError: true);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetRunning(false);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning)
        {
            _cts?.Cancel();
            CancelButton.IsEnabled = false;
            SetStatus("Cancelling...", isError: false);
            return;
        }

        DialogResult = false;
    }

    private void SetRunning(bool running, string? message = null)
    {
        _isRunning = running;
        BinPortTextBox.IsEnabled = !running;
        DestinationTextBox.IsEnabled = !running;
        BrowseButton.IsEnabled = !running;
        CleanupRemoteCheckBox.IsEnabled = !running;
        LoadIntoViewerCheckBox.IsEnabled = !running;
        CancelButton.Content = running ? "Stop" : "Cancel";
        if (!running) CancelButton.IsEnabled = true;
        BusyBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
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

    private static byte[] LoadEmbeddedPayload()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("ps4_save_decrypt.bin", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(resName))
            throw new FileNotFoundException("Embedded resource 'ps4_save_decrypt.bin' was not found.");

        using var stream = asm.GetManifestResourceStream(resName)!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
