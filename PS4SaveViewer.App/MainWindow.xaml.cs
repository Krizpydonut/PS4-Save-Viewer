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
