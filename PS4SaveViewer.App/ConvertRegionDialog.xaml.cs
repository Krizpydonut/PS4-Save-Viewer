using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public sealed class SavePickerOption
{
    public SavePickerOption(SaveItemViewModel save)
    {
        Save = save;
    }

    public SaveItemViewModel Save { get; }

    public override string ToString() =>
        $"{Save.GameName} — {Save.TitleId} [{Save.RegionCode}] ({Save.SaveDirectoryName})";
}

public partial class ConvertRegionDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly List<SavePickerOption> _availableOptions = new();
    private bool _suppressSelectionEvents;

    public string ConvertedOutputFolder { get; private set; } = string.Empty;
    public RegionConvertResult? ConvertResult { get; private set; }

    public ConvertRegionDialog(MainViewModel vm)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        _vm = vm;

        foreach (var s in vm.AllSaves.Where(s => s.CanSendToFakeUsb))
            _availableOptions.Add(new SavePickerOption(s));

        RefreshComboBoxes(null, null);
        UpdatePreviewAndValidation(notifySameRegion: false);
    }

    private void RefreshComboBoxes(SaveItemViewModel? selectSource, SaveItemViewModel? selectDummy)
    {
        _suppressSelectionEvents = true;
        try
        {
            SourceComboBox.ItemsSource = null;
            SourceComboBox.ItemsSource = _availableOptions;

            DummyComboBox.ItemsSource = null;
            DummyComboBox.ItemsSource = _availableOptions;

            SourceComboBox.SelectedItem = selectSource is not null
                ? _availableOptions.FirstOrDefault(o =>
                    string.Equals(o.Save.SavePath, selectSource.SavePath, StringComparison.OrdinalIgnoreCase))
                : null;

            DummyComboBox.SelectedItem = selectDummy is not null
                ? _availableOptions.FirstOrDefault(o =>
                    string.Equals(o.Save.SavePath, selectDummy.SavePath, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private SaveItemViewModel? CurrentSource => (SourceComboBox.SelectedItem as SavePickerOption)?.Save;
    private SaveItemViewModel? CurrentDummy => (DummyComboBox.SelectedItem as SavePickerOption)?.Save;

    private void Picker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelectionEvents)
            UpdatePreviewAndValidation(notifySameRegion: true);
    }

    private void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var picked = BrowseForDecryptedSave("Select the decrypted save folder to convert");
        if (picked is null) return;

        AddOrSelectOption(picked, asSource: true);
    }

    private void BrowseDummy_Click(object sender, RoutedEventArgs e)
    {
        var picked = BrowseForDecryptedSave(
            "Select a decrypted dummy save folder from a different region",
            preferDifferentTitleFrom: CurrentSource);
        if (picked is null) return;

        AddOrSelectOption(picked, asSource: false);
    }

    private SaveItemViewModel? BrowseForDecryptedSave(string title, SaveItemViewModel? preferDifferentTitleFrom = null)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return null;

        var found = _vm.ScanDecryptedSavesForUpload(new[] { dialog.FolderName });
        if (found.Count == 0)
        {
            AppDialog.ShowWarning(
                this,
                "Not a Decrypted PS4 Save",
                "The selected folder does not contain a decrypted PS4 save (missing sce_sys\\param.sfo or param.sfo).");
            return null;
        }

        if (found.Count > 1 && preferDifferentTitleFrom is not null)
        {
            return found.FirstOrDefault(s => SaveRegionConverterService.ValidatePair(preferDifferentTitleFrom.Model, s.Model).IsValid)
                   ?? found[0];
        }

        return found[0];
    }

    private void AddOrSelectOption(SaveItemViewModel save, bool asSource)
    {
        var existing = _availableOptions.FirstOrDefault(o =>
            string.Equals(o.Save.SavePath, save.SavePath, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
            _availableOptions.Add(new SavePickerOption(save));
        else
            save = existing.Save;

        var prevSource = asSource ? save : CurrentSource;
        var prevDummy = asSource ? CurrentDummy : save;
        RefreshComboBoxes(prevSource, prevDummy);
        UpdatePreviewAndValidation(notifySameRegion: true);
    }

    private void UpdatePreviewAndValidation(bool notifySameRegion)
    {
        var src = CurrentSource;
        var dst = CurrentDummy;

        SourceComboPlaceholder.Visibility = src is null ? Visibility.Visible : Visibility.Collapsed;
        DummyComboPlaceholder.Visibility = dst is null ? Visibility.Visible : Visibility.Collapsed;

        if (src is null)
        {
            SourceEmptyText.Visibility = Visibility.Visible;
            SourceCardContent.Visibility = Visibility.Collapsed;
        }
        else
        {
            SourceEmptyText.Visibility = Visibility.Collapsed;
            SourceCardContent.DataContext = src;
            SourceCardContent.Visibility = Visibility.Visible;
            int srcPayloadCount = SaveRegionConverterService.ListPayloadRelativePaths(src.Model).Count;
            SourcePayloadInfoText.Text = $"{srcPayloadCount} payload file(s)";
        }

        if (dst is null)
        {
            DummyEmptyText.Visibility = Visibility.Visible;
            DummyCardContent.Visibility = Visibility.Collapsed;
        }
        else
        {
            DummyEmptyText.Visibility = Visibility.Collapsed;
            DummyCardContent.DataContext = dst;
            DummyCardContent.Visibility = Visibility.Visible;
            int dstPayloadCount = SaveRegionConverterService.ListPayloadRelativePaths(dst.Model).Count;
            DummyPayloadInfoText.Text = $"{dstPayloadCount} payload file(s)";
        }

        var (isValid, errorMsg) = SaveRegionConverterService.ValidatePair(src?.Model, dst?.Model);
        ConvertButton.IsEnabled = isValid;

        if (!isValid)
        {
            StatusText.Text = errorMsg ?? "Select a decrypted save to convert and a different-region dummy save.";
            StatusText.Foreground = (Brush)FindResource(src is not null && dst is not null ? "BadgeCnFg" : "TextSecondaryBrush");

            if (notifySameRegion && src is not null && dst is not null)
            {
                AppDialog.ShowWarning(
                    this,
                    "Same Region Selected",
                    errorMsg ?? "You selected the same region. Please select a dummy save from a different region.");
            }
            return;
        }

        var srcPayloads = SaveRegionConverterService.ListPayloadRelativePaths(src!.Model);
        var dstPayloads = SaveRegionConverterService.ListPayloadRelativePaths(dst!.Model);
        if (srcPayloads.Count == 0)
        {
            ConvertButton.IsEnabled = false;
            StatusText.Text = "The selected source save has no payload files outside sce_sys/.";
            StatusText.Foreground = (Brush)FindResource("BadgeCnFg");
            return;
        }

        var notes = new List<string>
        {
            $"Ready: {src.TitleId} ({src.RegionCode}) -> {dst.TitleId} ({dst.RegionCode})."
        };

        if (!srcPayloads.SequenceEqual(dstPayloads, StringComparer.OrdinalIgnoreCase))
            notes.Add("Warning: Payload file names differ between source and dummy saves — this game may not support region conversion, though you can still try it experimentally.");
        else
            notes.Add("Experimental: Swaps decrypted payload files into the target dummy shell. Works for games sharing the same internal format across regions.");

        StatusText.Text = string.Join(" ", notes);
        StatusText.Foreground = (Brush)FindResource("TextSecondaryBrush");
    }

    private void Convert_Click(object sender, RoutedEventArgs e)
    {
        var src = CurrentSource;
        var dst = CurrentDummy;
        if (src is null || dst is null) return;

        var (isValid, err) = SaveRegionConverterService.ValidatePair(src.Model, dst.Model);
        if (!isValid)
        {
            AppDialog.ShowWarning(this, "Same Region Selected", err ?? "Please select a dummy save from a different region.");
            return;
        }

        var srcPayloads = SaveRegionConverterService.ListPayloadRelativePaths(src.Model);
        var dstPayloads = SaveRegionConverterService.ListPayloadRelativePaths(dst.Model);
        string mismatchNote = !srcPayloads.SequenceEqual(dstPayloads, StringComparer.OrdinalIgnoreCase)
            ? "\n\nNotice: The payload filenames differ between your source and dummy saves, which makes incompatibility more likely."
            : string.Empty;

        bool proceed = AppDialog.Confirm(
            this,
            "Experimental Feature — Compatibility Warning",
            $"Converting {src.TitleId} ({src.RegionCode}) -> {dst.TitleId} ({dst.RegionCode}) is experimental and does not work for every game.\n\n" +
            "Games that store Title IDs, custom checksums, or extra encryption inside the save data—or have different patch/DLC versions—may reject the converted save or report it as corrupted." +
            mismatchNote +
            "\n\nYour original and dummy saves will not be modified, and a new output folder will be created. Continue anyway?",
            confirmText: "Continue",
            cancelText: "Cancel");

        if (!proceed) return;

        var folderDialog = new OpenFolderDialog
        {
            Title = "Choose destination parent folder for the converted save"
        };

        string? suggestedParent = Path.GetDirectoryName(dst.SavePath);
        if (!string.IsNullOrEmpty(suggestedParent) && Directory.Exists(suggestedParent))
            folderDialog.InitialDirectory = suggestedParent;

        if (folderDialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(folderDialog.FolderName))
            return;

        string suggestedFolderName = SaveRegionConverterService.BuildSuggestedOutputFolderName(dst.Model);
        string outputFolder = Path.Combine(folderDialog.FolderName, suggestedFolderName);

        if (Directory.Exists(outputFolder))
        {
            bool overwrite = AppDialog.Confirm(
                this,
                "Overwrite Output Folder?",
                $"A converted folder already exists at:\n{outputFolder}\n\nReplace it?",
                confirmText: "Replace",
                cancelText: "Cancel");

            if (!overwrite) return;
        }

        try
        {
            bool copyDesc = CopyDescriptionsCheckBox.IsChecked == true;
            var result = SaveRegionConverterService.ConvertDecryptedSaveRegion(src.Model, dst.Model, outputFolder, copyDesc);
            ConvertedOutputFolder = result.OutputFolder;
            ConvertResult = result;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppDialog.ShowWarning(this, "Region Conversion Failed", ex.Message);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
