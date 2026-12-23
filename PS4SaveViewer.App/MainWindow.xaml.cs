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

    private void AddToPs4Button_Click(object sender, RoutedEventArgs e)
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
            AppDialog.ShowWarning(this, "PS4 Connection Failed", $"Could not load saves from {dialog.Host}:{dialog.Port}.\n\n{error}");
        }
    }

    private async void SendSelectedToPs4_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetActiveSelectedSaves();
        if (selected.Count >= 2)
        {
            await RunBatchSendToPs4Async(selected);
            return;
        }

        if (_vm.SelectedSave is null || !_vm.SelectedSave.CanSendToFakeUsb) return;
        await OpenSendToPs4DialogAsync(
            _vm.SelectedSave.GameName,
            _vm.SelectedSave.SavePath,
            _vm.SelectedSave.SaveDirectoryName,
            _vm.SelectedSave);
    }

    private async void SendFolderToPs4_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select one or more decrypted PS4 save folders",
            Multiselect = true
        };

        if (dialog.ShowDialog(this) != true || dialog.FolderNames.Length == 0)
            return;

        var saves = _vm.ScanDecryptedSavesForUpload(dialog.FolderNames);
        if (saves.Count == 0)
        {
            AppDialog.ShowWarning(this, "No Decrypted Saves Found", "None of the selected folders contain a decrypted PS4 save (missing sce_sys\\param.sfo or param.sfo).");
            return;
        }

        if (saves.Count == 1)
        {
            var single = saves[0];
            await OpenSendToPs4DialogAsync(
                single.GameName,
                single.SavePath,
                Ps4FtpService.BuildFakeUsbTargetFolderName(single.Model),
                single);
            return;
        }

        await RunBatchSendToPs4Async(saves);
    }

    private async Task OpenSendToPs4DialogAsync(
        string title,
        string localSaveFolder,
        string defaultRemoteName,
        SaveItemViewModel? incomingSave = null)
    {
        var dialog = new SendToPs4Dialog(title, localSaveFolder, defaultRemoteName, incomingSave, _vm.LookupService)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            if (_vm.IsFtpConnected)
            {
                await _vm.RefreshAsync();
            }

            AppDialog.ShowInfo(
                this,
                "Sent to PS4 Fake USB",
                $"Saved decrypted save files to:\n{dialog.UploadedRemotePath}\n\nDirectory: /data/fakeusb/PS4/APOLLO\nOpen Apollo Save Tool → USB Saves on your PS4 to import or copy it.");
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RunRefreshAsync();
    }

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && _vm.CanRefresh)
        {
            e.Handled = true;
            await RunRefreshAsync();
        }
    }

    private async Task RunRefreshAsync()
    {
        string? error = await _vm.RefreshAsync();
        if (!string.IsNullOrEmpty(error))
        {
            AppDialog.ShowWarning(this, "Refresh Failed", $"Could not refresh saves from PS4.\n\n{error}");
        }
    }

    private async void DownloadFromPs4_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetActiveSelectedSaves();
        if (selected.Count >= 2)
        {
            await RunBatchDownloadToPcAsync(selected.Where(s => s.CanDownloadFromPs4).ToList());
            return;
        }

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
            AppDialog.ShowWarning(this, "Download Failed", $"Could not download save from PS4.\n\n{error}");
        }
        else if (!string.IsNullOrEmpty(savedPath))
        {
            bool openFolder = AppDialog.Confirm(
                this,
                "Download Complete",
                $"Saved to:\n{savedPath}\n\nOpen this folder in File Explorer?",
                confirmText: "Open Folder",
                cancelText: "Close");

            if (openFolder)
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

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var activeSelected = GetActiveSelectedSaves();
        if (activeSelected.Count >= 2)
        {
            await RunDeleteWithConfirmationAsync(activeSelected);
            return;
        }

        if (_vm.SelectedSave is not null)
            await RunDeleteWithConfirmationAsync(new[] { _vm.SelectedSave });
    }

    private async Task RunDeleteWithConfirmationAsync(IReadOnlyList<SaveItemViewModel> scopeSaves)
    {
        if (scopeSaves.Count == 0) return;

        var deletable = scopeSaves.Where(s => s.CanDeleteSave).ToList();
        int excluded = scopeSaves.Count - deletable.Count;

        if (deletable.Count == 0)
        {
            AppDialog.ShowWarning(
                this,
                "Cannot Delete Selected Saves",
                "Internal PS4 HDD saves cannot be deleted safely over plain FTP.\n\nSelect local or Fake USB saves to delete.");
            return;
        }

        if (deletable.Count == 1 && excluded == 0)
        {
            var save = deletable[0];
            var confirm = AppDialog.Confirm(
                this,
                "Confirm Delete Save",
                $"Are you sure you want to permanently delete this save?\n\nGame: {save.GameName} ({save.TitleId})\nSlot: {save.SaveDirectoryName}\nLocation: {save.SavePath}\n\nThis action cannot be undone.",
                confirmText: "Delete",
                cancelText: "Cancel",
                isDanger: true);

            if (!confirm) return;

            string? error = await _vm.DeleteSaveAsync(save);
            if (!string.IsNullOrEmpty(error))
            {
                AppDialog.ShowWarning(this, "Delete Failed", $"Could not delete save.\n\n{error}");
            }
            return;
        }

        var batchDialog = new BatchDeleteDialog(_vm, deletable, excluded)
        {
            Owner = this
        };

        if (batchDialog.ShowDialog() == true && batchDialog.DeleteErrors.Count > 0)
        {
            AppDialog.ShowWarning(
                this,
                "Delete Completed with Errors",
                $"Deleted: {batchDialog.DeletedCount}\nFailed: {batchDialog.DeleteErrors.Count}\n\n{string.Join(Environment.NewLine, batchDialog.DeleteErrors.Take(6))}");
        }
    }

    private async void SendZipToPs4_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select a modded / decrypted PS4 save .zip archive",
            Filter = "ZIP Archives (*.zip)|*.zip"
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
            return;

        await HandleZipSendToPs4Async(dialog.FileName);
    }

    private async Task HandleZipSendToPs4Async(string zipPath)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ps4sv_extract_{Guid.NewGuid():N}");
        try
        {
            var extracted = await Task.Run(() => SaveArchiveService.ExtractDecryptedSavesFromZip(zipPath, tempDir));
            if (extracted.Count == 0)
            {
                AppDialog.ShowWarning(
                    this,
                    "No Decrypted Saves Found",
                    "The selected .zip archive does not contain any decrypted PS4 saves (no param.sfo found inside).");
                return;
            }

            if (extracted.Count == 1)
            {
                var single = extracted[0];
                var scannedSingle = _vm.ScanDecryptedSavesForUpload(new[] { single.SaveFolder }).FirstOrDefault();
                string title = $"{single.Sfo.MainTitle ?? single.TitleId} ({single.TitleId})";
                await OpenSendToPs4DialogAsync(title, single.SaveFolder, single.SuggestedFolderName, scannedSingle);
                return;
            }

            var zipSaves = _vm.ScanDecryptedSavesForUpload(new[] { tempDir });
            if (zipSaves.Count == 0)
            {
                AppDialog.ShowWarning(
                    this,
                    "No Decrypted Saves Found",
                    "The selected .zip archive does not contain any valid decrypted PS4 saves.");
                return;
            }

            await RunBatchSendToPs4Async(zipSaves);
        }
        catch (Exception ex)
        {
            AppDialog.ShowWarning(this, "ZIP Extraction Failed", ex.Message);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    private async void BatchSendSelected_Click(object sender, RoutedEventArgs e)
    {
        await RunBatchSendToPs4Async(GetActiveSelectedSaves());
    }

    private async void BatchDownloadSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = GetActiveSelectedSaves().Where(s => s.CanDownloadFromPs4).ToList();
        await RunBatchDownloadToPcAsync(targets);
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        var listBox = _vm.ShowDrilledGroupSaves ? GroupSavesListBox : FlatSavesListBox;
        listBox.UnselectAll();
        _vm.UpdateSelection(Array.Empty<SaveItemViewModel>());
    }

    private async void BatchSendToPs4_Click(object sender, RoutedEventArgs e)
    {
        await RunBatchSendToPs4Async(GetBatchScopeSaves());
    }

    private async void SendGroupSaves_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ActiveGameGroup is null) return;
        await RunBatchSendToPs4Async(_vm.ActiveGameGroup.Saves.ToList());
    }

    private async Task RunBatchSendToPs4Async(IReadOnlyList<SaveItemViewModel> scopeSaves)
    {
        var targets = scopeSaves.Where(s => s.CanSendToFakeUsb).ToList();
        int excludedCount = scopeSaves.Count - targets.Count;

        if (targets.Count == 0)
        {
            AppDialog.ShowWarning(
                this,
                "No Decrypted Saves Selected",
                "Only local decrypted save folders (containing PARAM.SFO) can be sent to PS4 Fake USB.\n\nSelect at least one local decrypted save and try again.");
            return;
        }

        var dialog = new BatchSendPs4Dialog(_vm, targets, excludedCount)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true) return;

        if (_vm.IsFtpConnected)
            await _vm.RefreshAsync();

        if (dialog.UploadErrors.Count > 0)
        {
            AppDialog.ShowWarning(
                this,
                "Batch Send Completed with Errors",
                $"Uploaded: {dialog.UploadedCount}\nSkipped: {dialog.SkippedCount}\nFailed: {dialog.UploadErrors.Count}\n\n{string.Join(Environment.NewLine, dialog.UploadErrors.Take(6))}");
        }
        else
        {
            AppDialog.ShowInfo(
                this,
                "Sent to PS4 Fake USB",
                $"Uploaded: {dialog.UploadedCount} save(s)\nSkipped: {dialog.SkippedCount}\n\nDirectory: /data/fakeusb/PS4/APOLLO\nOpen Apollo Save Tool → USB Saves on your PS4 to import or copy them.");
        }
    }

    private async void BatchDownloadToPc_Click(object sender, RoutedEventArgs e)
    {
        var targets = GetBatchScopeSaves().Where(s => s.CanDownloadFromPs4).ToList();
        await RunBatchDownloadToPcAsync(targets);
    }

    private async void DownloadGroupSaves_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ActiveGameGroup is null) return;
        var targets = _vm.ActiveGameGroup.Saves.Where(s => s.CanDownloadFromPs4).ToList();
        await RunBatchDownloadToPcAsync(targets);
    }

    private async Task RunBatchDownloadToPcAsync(IReadOnlyList<SaveItemViewModel> targets)
    {
        if (targets.Count == 0)
        {
            AppDialog.ShowWarning(this, "No Remote PS4 Saves", "Connect to your PS4 via FTP and select remote saves to download.");
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = $"Choose destination folder for {targets.Count} PS4 save(s)"
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        var (ok, failed, errors) = await _vm.BatchDownloadSavesFromPs4Async(targets, dialog.FolderName);
        if (failed > 0)
        {
            AppDialog.ShowWarning(this, "Batch Download Finished with Errors", $"Downloaded: {ok}\nFailed: {failed}\n\n{string.Join(Environment.NewLine, errors.Take(6))}");
        }
        else
        {
            bool open = AppDialog.Confirm(
                this,
                "Batch Download Complete",
                $"Downloaded {ok} save(s) to:\n{dialog.FolderName}\n\nOpen this folder in File Explorer?",
                confirmText: "Open Folder",
                cancelText: "Close");

            if (open)
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dialog.FolderName}\"") { UseShellExecute = true });
        }
    }

    private async void BackupSelectedZip_Click(object sender, RoutedEventArgs e)
    {
        var save = _vm.SelectedSave;
        if (save is null) return;

        var dialog = new SaveFileDialog
        {
            Title = "Backup PS4 Save as ZIP",
            Filter = "ZIP Archive (*.zip)|*.zip",
            FileName = SaveArchiveService.BuildOrganizedZipFileName(save.Model)
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
            return;

        string? error = await _vm.BackupSaveAsZipAsync(save, dialog.FileName);
        if (!string.IsNullOrEmpty(error))
            AppDialog.ShowWarning(this, "Backup Failed", error);
        else
            AppDialog.ShowInfo(this, "Backup Created", $"Saved backup archive:\n{dialog.FileName}");
    }

    private void EditNote_Click(object sender, RoutedEventArgs e)
    {
        var save = _vm.SelectedSave;
        if (save is null) return;

        var dialog = new EditNoteDialog($"{save.GameName} ({save.TitleId})", save.UserNote)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            _vm.SaveUserNote(save, dialog.NoteText);
        }
    }

    private async void CompareBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasAnySaves) return;

        var dialog = new OpenFolderDialog
        {
            Title = "Select your PC PS4 saves backup folder to compare against"
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        await _vm.CompareWithBackupFolderAsync(dialog.FolderName);
    }

    private void ClearBackupComparison_Click(object sender, RoutedEventArgs e)
    {
        _vm.ClearBackupComparison();
    }

    private void SavesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, FlatSavesListBox) && !_vm.IsFlatMode) return;
        if (ReferenceEquals(sender, GroupSavesListBox) && !_vm.ShowDrilledGroupSaves) return;

        if (sender is ListBox lb)
        {
            _vm.UpdateSelection(lb.SelectedItems.OfType<SaveItemViewModel>());
        }
    }

    private void SaveListItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item && item.IsSelected)
        {
            var listBox = _vm.ShowDrilledGroupSaves ? GroupSavesListBox : FlatSavesListBox;
            if (listBox.SelectedItems.Count > 1)
            {
                e.Handled = true;
            }
        }
    }

    private void SaveCardContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        if (menu.PlacementTarget is FrameworkElement fe && fe.DataContext is SaveItemViewModel vm)
        {
            var activeSelected = GetActiveSelectedSaves();
            bool isMulti = activeSelected.Count > 1 && activeSelected.Contains(vm);
            if (!isMulti)
            {
                _vm.SelectedSave = vm;
            }

            int sendableCount = isMulti ? activeSelected.Count(s => s.CanSendToFakeUsb) : (vm.CanSendToFakeUsb ? 1 : 0);
            int downloadableCount = isMulti ? activeSelected.Count(s => s.CanDownloadFromPs4) : (vm.CanDownloadFromPs4 ? 1 : 0);
            int deletableCount = isMulti ? activeSelected.Count(s => s.CanDeleteSave) : (vm.CanDeleteSave ? 1 : 0);

            foreach (object item in menu.Items)
            {
                if (item is not MenuItem mi) continue;
                switch (mi.Name)
                {
                    case "CtxSend":
                        mi.Visibility = sendableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                        mi.Header = sendableCount > 1
                            ? $"Send {sendableCount} Saves to PS4..."
                            : "Send to PS4 (Fake USB)...";
                        break;
                    case "CtxDownload":
                        mi.Visibility = downloadableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                        mi.Header = downloadableCount > 1
                            ? $"Download {downloadableCount} Saves to PC..."
                            : "Download to PC...";
                        break;
                    case "CtxDecryptDownload":
                        mi.Visibility = (!isMulti && vm.CanDecryptWithPayload) ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "CtxOpenFolder":
                        mi.Visibility = vm.CanOpenInExplorer ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "CtxDelete":
                        mi.IsEnabled = deletableCount > 0;
                        mi.Header = deletableCount > 1
                            ? $"Delete {deletableCount} Saves..."
                            : "Delete...";
                        break;
                }
            }
        }
    }

    private static GameGroupViewModel? GetContextMenuGroup(object sender)
    {
        ContextMenu? menu = sender as ContextMenu;
        if (menu is null && sender is MenuItem mi)
            menu = mi.Parent as ContextMenu;

        return (menu?.PlacementTarget as FrameworkElement)?.Tag as GameGroupViewModel
               ?? (menu?.PlacementTarget as FrameworkElement)?.DataContext as GameGroupViewModel;
    }

    private void GameGroupContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var group = GetContextMenuGroup(menu);
        if (group is null) return;

        int sendableCount = group.Saves.Count(s => s.CanSendToFakeUsb);
        int downloadableCount = group.Saves.Count(s => s.CanDownloadFromPs4);
        int deletableCount = group.Saves.Count(s => s.CanDeleteSave);

        foreach (object item in menu.Items)
        {
            if (item is not MenuItem mi) continue;
            switch (mi.Name)
            {
                case "GrpSend":
                    mi.Visibility = sendableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                    mi.Header = sendableCount > 1
                        ? $"Send {sendableCount} Saves to PS4..."
                        : "Send to PS4 (Fake USB)...";
                    break;
                case "GrpDownload":
                    mi.Visibility = downloadableCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                    mi.Header = downloadableCount > 1
                        ? $"Download {downloadableCount} Saves to PC..."
                        : "Download to PC...";
                    break;
                case "GrpBackupZip":
                    mi.Header = group.SaveCount > 1
                        ? $"Backup {group.SaveCount} Saves as ZIP..."
                        : "Backup as ZIP...";
                    break;
                case "GrpDelete":
                    mi.IsEnabled = deletableCount > 0;
                    mi.Header = deletableCount > 1
                        ? $"Delete {deletableCount} Saves..."
                        : "Delete...";
                    break;
            }
        }
    }

    private async void GameGroupSend_Click(object sender, RoutedEventArgs e)
    {
        var group = GetContextMenuGroup(sender);
        if (group is null) return;

        var sendable = group.Saves.Where(s => s.CanSendToFakeUsb).ToList();
        if (sendable.Count == 1)
        {
            var s = sendable[0];
            await OpenSendToPs4DialogAsync(s.GameName, s.SavePath, Ps4FtpService.BuildFakeUsbTargetFolderName(s.Model), s);
            return;
        }

        await RunBatchSendToPs4Async(group.Saves.ToList());
    }

    private async void GameGroupDownload_Click(object sender, RoutedEventArgs e)
    {
        var group = GetContextMenuGroup(sender);
        if (group is null) return;

        var targets = group.Saves.Where(s => s.CanDownloadFromPs4).ToList();
        await RunBatchDownloadToPcAsync(targets);
    }

    private async void GameGroupBackupZip_Click(object sender, RoutedEventArgs e)
    {
        var group = GetContextMenuGroup(sender);
        if (group is null || group.Saves.Count == 0) return;

        if (group.Saves.Count == 1)
        {
            var single = group.Saves[0];
            var singleDialog = new SaveFileDialog
            {
                Title = "Backup PS4 Save as ZIP",
                Filter = "ZIP Archive (*.zip)|*.zip",
                FileName = SaveArchiveService.BuildOrganizedZipFileName(single.Model)
            };
            if (singleDialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(singleDialog.FileName))
                return;

            string? singleErr = await _vm.BackupSaveAsZipAsync(single, singleDialog.FileName);
            if (!string.IsNullOrEmpty(singleErr))
                AppDialog.ShowWarning(this, "Backup Failed", singleErr);
            else
                AppDialog.ShowInfo(this, "Backup Created", $"Saved backup archive:\n{singleDialog.FileName}");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = $"Backup All {group.SaveCount} Saves for {group.GameName} as ZIP",
            Filter = "ZIP Archive (*.zip)|*.zip",
            FileName = SaveArchiveService.BuildGroupBackupZipFileName(group.GameName, group.TitleId, group.RegionCode, group.SaveCount)
        };

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
            return;

        string? error = await _vm.BackupGroupAsZipAsync(group, dialog.FileName);
        if (!string.IsNullOrEmpty(error))
            AppDialog.ShowWarning(this, "Backup Failed", error);
        else
            AppDialog.ShowInfo(this, "Backup Created", $"Saved {group.SaveCount} save(s) into:\n{dialog.FileName}");
    }

    private async void GameGroupDelete_Click(object sender, RoutedEventArgs e)
    {
        var group = GetContextMenuGroup(sender);
        if (group is null || group.Saves.Count == 0) return;
        await RunDeleteWithConfirmationAsync(group.Saves);
    }

    private async void DecryptAndDownload_Click(object sender, RoutedEventArgs e)
    {
        var save = _vm.SelectedSave;
        if (save is null || !save.CanDecryptWithPayload) return;

        var dialog = new DecryptPs4SaveDialog(save)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true || dialog.Result is null)
            return;

        var res = dialog.Result;
        if (dialog.ShouldLoadIntoViewer)
        {
            await _vm.LoadPathsAsync(new[] { res.LocalFolder }, append: true);
        }

        bool openFolder = AppDialog.Confirm(
            this,
            "Decryption & Transfer Complete",
            $"Decrypted and transferred {res.TransferredFileCount} file(s) to your PC!\n\nSaved to:\n{res.LocalFolder}",
            confirmText: "Open Folder",
            cancelText: "Close");

        if (openFolder)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{res.LocalFolder}\"") { UseShellExecute = true });
        }
    }

    private async void ConvertRegion_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ConvertRegionDialog(_vm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true || dialog.ConvertResult is null)
            return;

        var res = dialog.ConvertResult;
        await _vm.LoadPathsAsync(new[] { res.OutputFolder }, append: true);

        bool openFolder = AppDialog.Confirm(
            this,
            "Region Conversion Complete",
            $"Converted {res.SourceTitleId} -> {res.TargetTitleId} ({res.CopiedPayloadFileCount} payload file(s)).\n\nSaved to:\n{res.OutputFolder}\n\nIt has been loaded into PS4 Save Viewer. Open the folder in File Explorer?",
            confirmText: "Open Folder",
            cancelText: "Close");

        if (openFolder)
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{res.OutputFolder}\"") { UseShellExecute = true });
    }

    private void CopyTitleId_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSave is null) return;
        Clipboard.SetText(_vm.SelectedSave.TitleId);
    }

    private IReadOnlyList<SaveItemViewModel> GetActiveSelectedSaves()
    {
        var listBox = _vm.ShowDrilledGroupSaves ? GroupSavesListBox : FlatSavesListBox;
        return listBox.SelectedItems.OfType<SaveItemViewModel>().ToList();
    }

    private IReadOnlyList<SaveItemViewModel> GetBatchScopeSaves()
    {
        if (_vm.ShowDrilledGroupSaves)
        {
            var selected = GroupSavesListBox.SelectedItems.OfType<SaveItemViewModel>().ToList();
            return selected.Count > 1 ? selected : _vm.ActiveGroupSaves.ToList();
        }

        var flatSelected = FlatSavesListBox.SelectedItems.OfType<SaveItemViewModel>().ToList();
        return flatSelected.Count > 1 ? flatSelected : _vm.FilteredSaves.ToList();
    }

    private void SyncSelectionFromActiveListBox()
    {
        var listBox = _vm.ShowDrilledGroupSaves ? GroupSavesListBox : FlatSavesListBox;
        _vm.UpdateSelection(listBox.SelectedItems.OfType<SaveItemViewModel>());
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _vm.ClearSaves();
    }

    private void FlatMode_Click(object sender, RoutedEventArgs e)
    {
        _vm.IsGroupedByGame = false;
        SyncSelectionFromActiveListBox();
    }

    private void GameGroupCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is GameGroupViewModel group)
        {
            _vm.OpenGameGroup(group);
            SyncSelectionFromActiveListBox();
        }
    }

    private void BackToGames_Click(object sender, RoutedEventArgs e)
    {
        _vm.CloseGameGroup();
        _vm.UpdateSelection(Array.Empty<SaveItemViewModel>());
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
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return;

        if (paths.Length == 1 &&
            File.Exists(paths[0]) &&
            paths[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            _vm.IsFtpConnected)
        {
            bool sendZip = AppDialog.Confirm(
                this,
                "Modded Save ZIP Dropped",
                $"You are connected to PS4 via FTP.\n\nSend '{Path.GetFileName(paths[0])}' directly to PS4 Fake USB (/data/fakeusb/PS4/APOLLO/)?",
                confirmText: "Send to PS4",
                cancelText: "Cancel");

            if (sendZip)
            {
                await HandleZipSendToPs4Async(paths[0]);
            }
            return;
        }

        await _vm.LoadPathsAsync(paths, append: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }
}
