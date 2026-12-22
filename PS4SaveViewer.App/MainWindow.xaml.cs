using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;

        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _vm.Dispose();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length > 0)
        {
            await _vm.LoadPathsAsync(args);
        }
    }

    private void MoreMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.DataContext = DataContext;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void MoreContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        ThemeLightMenuItem.IsChecked = ThemeManager.CurrentMode == AppThemeMode.Light;
        ThemeDarkMenuItem.IsChecked = ThemeManager.CurrentMode == AppThemeMode.Dark;
        ThemeSystemMenuItem.IsChecked = ThemeManager.CurrentMode == AppThemeMode.System;
    }

    private void ThemeMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item &&
            item.Tag is string tag &&
            Enum.TryParse<AppThemeMode>(tag, out var mode))
        {
            ThemeManager.SetMode(mode);
        }
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select PS4 SAVEDATA folder, Account folder, or Save folder",
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FolderNames.Length > 0)
        {
            await _vm.LoadPathsAsync(dialog.FolderNames);
        }
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select PS4 PARAM.SFO or Encrypted Save (.bin / container)",
            Filter = "PS4 Save Files (param.sfo;*.bin)|param.sfo;*.bin|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            await _vm.LoadPathsAsync(dialog.FileNames);
        }
    }

    private async void ScanDrives_Click(object sender, RoutedEventArgs e)
    {
        await _vm.ScanConnectedDrivesAsync();
    }

    private async void ConnectPs4_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ConnectPs4Dialog
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true) return;

        string? error = await _vm.LoadFromPs4Async(
            dialog.Host,
            dialog.Port,
            dialog.SelectedUserId,
            dialog.SelectedAccountLabel,
            dialog.SelectedSource);

        if (!string.IsNullOrEmpty(error))
        {
            MessageBox.Show(
                this,
                $"Could not load saves from {dialog.Host}:{dialog.Port}.\n\n{error}",
                "PS4 Connection Failed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void SendSelectedToPs4_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSave is null || !_vm.SelectedSave.CanSendToFakeUsb) return;
        OpenSendToPs4Dialog(
            _vm.SelectedSave.GameName,
            _vm.SelectedSave.SavePath,
            _vm.SelectedSave.SaveDirectoryName);
    }

    private void SendFolderToPs4_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select a decrypted PS4 save folder (containing param.sfo or sce_sys\\param.sfo)"
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        string folder = dialog.FolderName;
        bool hasSfo = File.Exists(Path.Combine(folder, "sce_sys", "param.sfo")) ||
                      File.Exists(Path.Combine(folder, "param.sfo"));
        if (!hasSfo)
        {
            MessageBox.Show(
                this,
                "The selected folder does not appear to be a decrypted PS4 save (missing sce_sys\\param.sfo or param.sfo).",
                "Not a Decrypted Save",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        string folderName = Path.GetFileName(folder);
        OpenSendToPs4Dialog(folderName, folder, folderName);
    }

    private void OpenSendToPs4Dialog(string title, string localSaveFolder, string defaultRemoteName)
    {
        var dialog = new SendToPs4Dialog(title, localSaveFolder, defaultRemoteName)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            MessageBox.Show(
                this,
                $"Saved decrypted save files to:\n{dialog.UploadedRemotePath}\n\nDirectory: /data/fakeusb/PS4/APOLLO\nOpen Apollo Save Tool → USB Saves on your PS4 to import or copy it.",
                "Sent to PS4 Fake USB",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private async void DownloadFromPs4_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSave is null || !_vm.SelectedSave.CanDownloadFromPs4) return;

        var dialog = new OpenFolderDialog
        {
            Title = "Choose destination folder on your PC"
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        var (savedPath, error) = await _vm.DownloadSaveFromPs4Async(_vm.SelectedSave, dialog.FolderName);
        if (!string.IsNullOrEmpty(error))
        {
            MessageBox.Show(
                this,
                $"Could not download save from PS4.\n\n{error}",
                "Download Failed",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        else if (!string.IsNullOrEmpty(savedPath))
        {
            var openResult = MessageBox.Show(
                this,
                $"Saved to:\n{savedPath}\n\nOpen this folder in File Explorer?",
                "Download Complete",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (openResult == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{savedPath}\"") { UseShellExecute = true });
            }
        }
    }

    private async void ResolveAll_Click(object sender, RoutedEventArgs e)
    {
        await _vm.LookupAllMissingAsync(forceRefresh: true);
    }

    private async void LookupSelected_Click(object sender, RoutedEventArgs e)
    {
        await _vm.LookupSelectedAsync();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _vm.ClearSaves();
    }

    private void FlatMode_Click(object sender, RoutedEventArgs e)
    {
        _vm.IsGroupedByGame = false;
    }

    private void GameGroupCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is GameGroupViewModel group)
        {
            _vm.OpenGameGroup(group);
        }
    }

    private void BackToGames_Click(object sender, RoutedEventArgs e)
    {
        _vm.CloseGameGroup();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.FilteredSaves.Count == 0) return;

        var dialog = new SaveFileDialog
        {
            Title = "Export PS4 Saves Report",
            Filter = "JSON Report (*.json)|*.json|CSV Spreadsheet (*.csv)|*.csv",
            FileName = $"ps4_saves_{DateTime.Now:yyyyMMdd_HHmmss}"
        };

        if (dialog.ShowDialog(this) == true)
        {
            var items = _vm.FilteredSaves.Select(s => s.Model).ToList();
            if (dialog.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                SaveExporter.ExportCsv(dialog.FileName, items);
            else
                SaveExporter.ExportJson(dialog.FileName, items);
        }
    }

    private void OpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSave is null) return;
        string path = _vm.SelectedSave.SavePath;
        if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        else if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
    }

    private void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSave is null) return;
        string summary = SaveExporter.BuildTextSummary(_vm.SelectedSave.Model);
        Clipboard.SetText(summary);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            await _vm.LoadPathsAsync(paths, append: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
    }
}
