using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.Core.Models;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly TitleLookupService _lookupService;
    private readonly SaveScannerService _scannerService;
    private CancellationTokenSource? _lookupCts;

    private SaveItemViewModel? _selectedSave;
    private SaveFileEntry? _selectedFile;
    private string _searchQuery = string.Empty;
    private string _selectedRegionFilter = "All Regions";
    private string _selectedFormatFilter = "All Formats";
    private bool _onlineLookupEnabled = true;
    private bool _isBusy;
    private bool _isGroupedByGame;
    private GameGroupViewModel? _activeGameGroup;
    private bool _isFtpConnected;
    private string _ftpAccountIndicator = string.Empty;
    private string _ftpConnectionTooltip = string.Empty;
    private string _statusText = "Ready — Drop a PS4/SAVEDATA folder, save folder, .bin, or PARAM.SFO anywhere.";
    private string _selectedFilePreview = "Select a file above to inspect its header bytes.";

    public MainViewModel()
    {
        _lookupService = new TitleLookupService();
        _scannerService = new SaveScannerService(_lookupService);
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, bool isDark)
    {
        foreach (var item in AllSaves)
        {
            item.RefreshThemeBrushes();
        }
        foreach (var group in GameGroups)
        {
            group.Refresh();
        }
    }

    public ObservableCollection<SaveItemViewModel> AllSaves { get; } = new();
    public ObservableCollection<SaveItemViewModel> FilteredSaves { get; } = new();
    public ObservableCollection<GameGroupViewModel> GameGroups { get; } = new();
    public ObservableCollection<SaveItemViewModel> ActiveGroupSaves { get; } = new();

    public IReadOnlyList<string> RegionFilterOptions { get; } = new[]
    {
        "All Regions", "US", "EU", "JP", "AS", "KR", "CN", "MULTI", "UNKNOWN"
    };

    public IReadOnlyList<string> FormatFilterOptions { get; } = new[]
    {
        "All Formats", "Decrypted", "Encrypted USB", "PS4 HDD", "Fake USB", "PARAM.SFO / Key Only"
    };

    public SaveItemViewModel? SelectedSave
    {
        get => _selectedSave;
        set
        {
            if (ReferenceEquals(_selectedSave, value)) return;
            _selectedSave = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedSave));
            SelectedFile = _selectedSave?.Files.FirstOrDefault();
        }
    }

    public bool HasSelectedSave => SelectedSave is not null;
    public bool HasAnySaves => AllSaves.Count > 0;

    public bool IsGroupedByGame
    {
        get => _isGroupedByGame;
        set
        {
            if (_isGroupedByGame == value) return;
            _isGroupedByGame = value;
            if (!value)
                _activeGameGroup = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFlatMode));
            OnPropertyChanged(nameof(ShowGroupList));
            OnPropertyChanged(nameof(ShowDrilledGroupSaves));
            OnPropertyChanged(nameof(ActiveGameGroup));
            OnPropertyChanged(nameof(CountSummary));
            RebuildGameGroups();
        }
    }

    public bool IsFlatMode => !_isGroupedByGame;
    public bool ShowGroupList => _isGroupedByGame && _activeGameGroup is null;
    public bool ShowDrilledGroupSaves => _isGroupedByGame && _activeGameGroup is not null;

    public GameGroupViewModel? ActiveGameGroup
    {
        get => _activeGameGroup;
        private set
        {
            if (ReferenceEquals(_activeGameGroup, value)) return;
            _activeGameGroup = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowGroupList));
            OnPropertyChanged(nameof(ShowDrilledGroupSaves));
            OnPropertyChanged(nameof(CountSummary));
        }
    }

    public string CountSummary
    {
        get
        {
            if (_isGroupedByGame)
            {
                return _activeGameGroup is not null
                    ? $"{ActiveGroupSaves.Count} save(s) in {_activeGameGroup.TitleId}"
                    : $"Showing {GameGroups.Count} game(s) • {FilteredSaves.Count} save(s)";
            }
            return $"Showing {FilteredSaves.Count} of {AllSaves.Count} save(s)";
        }
    }

    public SaveFileEntry? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (ReferenceEquals(_selectedFile, value)) return;
            _selectedFile = value;
            OnPropertyChanged();
            UpdateFilePreview(value);
        }
    }

    public string SelectedFilePreview
    {
        get => _selectedFilePreview;
        private set
        {
            _selectedFilePreview = value;
            OnPropertyChanged();
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (_searchQuery == value) return;
            _searchQuery = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public string SelectedRegionFilter
    {
        get => _selectedRegionFilter;
        set
        {
            if (_selectedRegionFilter == value) return;
            _selectedRegionFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public string SelectedFormatFilter
    {
        get => _selectedFormatFilter;
        set
        {
            if (_selectedFormatFilter == value) return;
            _selectedFormatFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public bool OnlineLookupEnabled
    {
        get => _onlineLookupEnabled;
        set
        {
            if (_onlineLookupEnabled == value) return;
            _onlineLookupEnabled = value;
            OnPropertyChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            _isBusy = value;
            OnPropertyChanged();
        }
    }

    public bool IsFtpConnected
    {
        get => _isFtpConnected;
        private set
        {
            _isFtpConnected = value;
            OnPropertyChanged();
        }
    }

    public string FtpAccountIndicator
    {
        get => _ftpAccountIndicator;
        private set
        {
            _ftpAccountIndicator = value;
            OnPropertyChanged();
        }
    }

    public string FtpConnectionTooltip
    {
        get => _ftpConnectionTooltip;
        private set
        {
            _ftpConnectionTooltip = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            _statusText = value;
            OnPropertyChanged();
        }
    }

    public async Task LoadPathsAsync(IEnumerable<string> paths, bool append = false)
    {
        var pathList = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (pathList.Count == 0) return;

        IsBusy = true;
        StatusText = "Scanning PS4 saves...";

        try
        {
            var scanned = await Task.Run(() => _scannerService.ScanPaths(pathList));

            if (!append)
            {
                AllSaves.Clear();
                IsFtpConnected = false;
                FtpAccountIndicator = string.Empty;
                FtpConnectionTooltip = string.Empty;
            }

            var existingIds = new HashSet<string>(AllSaves.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (var item in scanned)
            {
                if (existingIds.Add(item.Id))
                {
                    AllSaves.Add(new SaveItemViewModel(item));
                    added++;
                }
            }

            ApplyFilter();
            OnPropertyChanged(nameof(HasAnySaves));

            if (SelectedSave is null && FilteredSaves.Count > 0)
                SelectedSave = FilteredSaves[0];

            StatusText = AllSaves.Count == 0
                ? "No PS4 saves found in the selected path(s). Look for PS4/SAVEDATA, .bin sealed keys, or PARAM.SFO."
                : $"Loaded {AllSaves.Count} save(s) (+{added} new) • Cached titles: {_lookupService.CachedCount}";

            if (OnlineLookupEnabled && AllSaves.Count > 0)
            {
                await LookupAllMissingAsync(forceRefresh: false);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ScanConnectedDrivesAsync()
    {
        var candidateRoots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                string ps4SaveData = Path.Combine(drive.RootDirectory.FullName, "PS4", "SAVEDATA");
                string ps4Root = Path.Combine(drive.RootDirectory.FullName, "PS4");
                if (Directory.Exists(ps4SaveData))
                    candidateRoots.Add(ps4SaveData);
                else if (Directory.Exists(ps4Root))
                    candidateRoots.Add(ps4Root);
            }
            catch
            {
                // Ignore inaccessible drive
            }
        }

        if (candidateRoots.Count == 0)
        {
            StatusText = "No connected drives contain a \\PS4\\SAVEDATA folder.";
            return;
        }

        await LoadPathsAsync(candidateRoots, append: false);
    }

    public async Task<string?> LoadFromPs4Async(
        string host,
        int port,
        string? selectedUserId,
        string selectedAccountLabel = "All Accounts",
        Ps4ScanSource source = Ps4ScanSource.Both,
        bool append = false)
    {
        IsBusy = true;
        StatusText = $"Connecting to PS4 at {host}:{port}...";

        try
        {
            var progress = new Progress<string>(msg => StatusText = msg);
            var scanned = await Ps4FtpService.ScanSavesAsync(host, port, selectedUserId, _lookupService, progress, source: source);

            if (!append)
            {
                AllSaves.Clear();
            }

            FtpAccountIndicator = $"Account: {selectedAccountLabel}";
            FtpConnectionTooltip = $"Connected to {host}:{port} • Account: {selectedAccountLabel} • Source: {source}";
            IsFtpConnected = true;

            var existingIds = new HashSet<string>(AllSaves.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (var item in scanned)
            {
                if (existingIds.Add(item.Id))
                {
                    AllSaves.Add(new SaveItemViewModel(item));
                    added++;
                }
            }

            ApplyFilter();
            OnPropertyChanged(nameof(HasAnySaves));

            if (SelectedSave is null && FilteredSaves.Count > 0)
                SelectedSave = FilteredSaves[0];

            StatusText = AllSaves.Count == 0
                ? $"Connected to {host}:{port}, but no saves were found."
                : $"Loaded {AllSaves.Count} save(s) from PS4 ({host}:{port}) • Cached titles: {_lookupService.CachedCount}";

            if (OnlineLookupEnabled && AllSaves.Count > 0)
            {
                await LookupAllMissingAsync(forceRefresh: false);
            }

            return null;
        }
        catch (Exception ex)
        {
            StatusText = $"PS4 connection failed: {ex.Message}";
            return ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<(string? DownloadedPath, string? Error)> DownloadSaveFromPs4Async(
        SaveItemViewModel vm,
        string destinationRoot)
    {
        IsBusy = true;
        StatusText = $"Downloading {vm.GameName} ({vm.SaveDirectoryName}) from PS4...";

        try
        {
            var progress = new Progress<string>(msg => StatusText = msg);
            string savedFolder = await Ps4FtpService.DownloadRemoteSaveToPcAsync(vm.Model, destinationRoot, progress);
            StatusText = $"Downloaded save to {savedFolder}";
            return (savedFolder, null);
        }
        catch (Exception ex)
        {
            StatusText = $"Download failed: {ex.Message}";
            return (null, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LookupSelectedAsync()
    {
        if (SelectedSave is null) return;
        string? titleId = TitleRegionResolver.NormalizeTitleId(SelectedSave.TitleId);
        if (titleId is null)
        {
            StatusText = $"Cannot look up '{SelectedSave.TitleId}': not a valid PS4 Title ID.";
            return;
        }

        IsBusy = true;
        StatusText = $"Looking up {titleId} via PlayStation & SerialStation...";
        try
        {
            var meta = await _lookupService.LookupOnlineAsync(titleId, forceRefresh: true);
            foreach (var vm in AllSaves.Where(s => string.Equals(s.TitleId, titleId, StringComparison.OrdinalIgnoreCase)))
            {
                TitleLookupService.ApplyMetadataToSave(vm.Model, meta);
                vm.RefreshMetadataBindings();
            }

            ApplyFilter();
            StatusText = $"Resolved {titleId}: {meta.GameName} [{meta.RegionCode}] ({meta.Source})";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LookupAllMissingAsync(bool forceRefresh)
    {
        _lookupCts?.Cancel();
        _lookupCts = new CancellationTokenSource();
        var ct = _lookupCts.Token;

        var titleIds = AllSaves
            .Select(s => TitleRegionResolver.NormalizeTitleId(s.TitleId))
            .Where(id => id is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToList();

        if (titleIds.Count == 0) return;

        IsBusy = true;
        int completed = 0;
        using var gate = new SemaphoreSlim(4);

        try
        {
            var tasks = titleIds.Select(async tid =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var meta = await _lookupService.LookupOnlineAsync(tid, forceRefresh, ct);
                    int done = Interlocked.Increment(ref completed);

                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        foreach (var vm in AllSaves.Where(s => string.Equals(s.TitleId, tid, StringComparison.OrdinalIgnoreCase)))
                        {
                            TitleLookupService.ApplyMetadataToSave(vm.Model, meta);
                            vm.RefreshMetadataBindings();
                        }
                        StatusText = $"Resolving online titles ({done}/{titleIds.Count}): {tid} -> {meta.GameName}";
                    });
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks);
            ApplyFilter();
            StatusText = $"Loaded {AllSaves.Count} save(s) • Resolved {titleIds.Count} Title ID(s) • Cached titles: {_lookupService.CachedCount}";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Online lookup cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ClearSaves()
    {
        _lookupCts?.Cancel();
        AllSaves.Clear();
        FilteredSaves.Clear();
        GameGroups.Clear();
        ActiveGroupSaves.Clear();
        ActiveGameGroup = null;
        SelectedSave = null;
        SelectedFile = null;
        IsFtpConnected = false;
        FtpAccountIndicator = string.Empty;
        FtpConnectionTooltip = string.Empty;
        OnPropertyChanged(nameof(HasAnySaves));
        OnPropertyChanged(nameof(CountSummary));
        StatusText = "Cleared — Drop a PS4/SAVEDATA folder, save folder, .bin, or PARAM.SFO anywhere.";
    }

    private void ApplyFilter()
    {
        string q = _searchQuery.Trim();
        var previous = _selectedSave;

        var matches = AllSaves.Where(vm =>
        {
            if (_selectedRegionFilter != "All Regions" &&
                !string.Equals(vm.RegionCode, _selectedRegionFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_selectedFormatFilter == "Decrypted" && vm.Format != SaveFormat.Decrypted)
                return false;
            if (_selectedFormatFilter == "Encrypted USB" && vm.Format != SaveFormat.EncryptedUsb)
                return false;
            if (_selectedFormatFilter == "PS4 HDD" && vm.Format != SaveFormat.Ps4Ftp)
                return false;
            if (_selectedFormatFilter == "Fake USB" &&
                vm.Format is not (SaveFormat.Ps4FakeUsbDecrypted or SaveFormat.Ps4FakeUsbEncrypted))
                return false;
            if (_selectedFormatFilter == "PARAM.SFO / Key Only" &&
                vm.Format is not (SaveFormat.ParamSfoOnly or SaveFormat.SealedKeyOnly))
                return false;

            if (string.IsNullOrEmpty(q))
                return true;

            return vm.GameName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.SfoMainTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.TitleId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.AccountId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.SaveDirectoryName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   vm.RegionDisplay.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        FilteredSaves.Clear();
        foreach (var item in matches)
            FilteredSaves.Add(item);

        if (previous is not null && FilteredSaves.Contains(previous))
            SelectedSave = previous;
        else
            SelectedSave = FilteredSaves.FirstOrDefault();

        RebuildGameGroups();
        OnPropertyChanged(nameof(CountSummary));
    }

    public void OpenGameGroup(GameGroupViewModel? group)
    {
        if (group is null) return;
        ActiveGroupSaves.Clear();
        foreach (var save in group.Saves)
            ActiveGroupSaves.Add(save);

        ActiveGameGroup = group;
        SelectedSave = ActiveGroupSaves.FirstOrDefault();
    }

    public void CloseGameGroup()
    {
        ActiveGroupSaves.Clear();
        ActiveGameGroup = null;
    }

    private void RebuildGameGroups()
    {
        string? activeTitleId = _activeGameGroup?.TitleId;
        var previousSelected = _selectedSave;

        var grouped = FilteredSaves
            .GroupBy(s => s.TitleId, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GameGroupViewModel(
                g.Key,
                g.OrderBy(s => s.DisplaySubtitle, StringComparer.OrdinalIgnoreCase)
                 .ThenBy(s => s.SaveDirectoryName, StringComparer.OrdinalIgnoreCase)
                 .ToList()))
            .OrderBy(g => g.GameName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.TitleId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        GameGroups.Clear();
        foreach (var grp in grouped)
            GameGroups.Add(grp);

        if (_isGroupedByGame && !string.IsNullOrEmpty(activeTitleId))
        {
            var matchingGroup = GameGroups.FirstOrDefault(g =>
                string.Equals(g.TitleId, activeTitleId, StringComparison.OrdinalIgnoreCase));

            if (matchingGroup is not null)
            {
                ActiveGroupSaves.Clear();
                foreach (var s in matchingGroup.Saves)
                    ActiveGroupSaves.Add(s);

                _activeGameGroup = matchingGroup;
                OnPropertyChanged(nameof(ActiveGameGroup));
                OnPropertyChanged(nameof(ShowGroupList));
                OnPropertyChanged(nameof(ShowDrilledGroupSaves));

                SelectedSave = previousSelected is not null && ActiveGroupSaves.Contains(previousSelected)
                    ? previousSelected
                    : ActiveGroupSaves.FirstOrDefault();
            }
            else
            {
                ActiveGroupSaves.Clear();
                ActiveGameGroup = null;
            }
        }
    }

    private void UpdateFilePreview(SaveFileEntry? entry)
    {
        if (entry is null)
        {
            SelectedFilePreview = "Select a file above to inspect its header bytes.";
            return;
        }

        if (entry.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            SelectedFilePreview = $"Remote PS4 file: {entry.FullPath}\nSize: {entry.FormattedSize} ({entry.SizeBytes:N0} bytes)\n\nRaw container bytes stay on the PS4. Check the PARAM.SFO / Sealed Key tab for extracted metadata.";
            return;
        }

        if (!File.Exists(entry.FullPath))
        {
            SelectedFilePreview = "Select a file above to inspect its header bytes.";
            return;
        }

        try
        {
            const int maxBytes = 512;
            byte[] buffer = new byte[Math.Min(maxBytes, entry.SizeBytes)];
            using (var fs = File.OpenRead(entry.FullPath))
            {
                int totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    int read = fs.Read(buffer, totalRead, buffer.Length - totalRead);
                    if (read == 0) break;
                    totalRead += read;
                }
                if (totalRead < buffer.Length)
                    Array.Resize(ref buffer, totalRead);
            }

            SelectedFilePreview = FormatHexDump(buffer, entry.SizeBytes);
        }
        catch (Exception ex)
        {
            SelectedFilePreview = $"Unable to read file: {ex.Message}";
        }
    }

    private static string FormatHexDump(byte[] data, long totalSize)
    {
        if (data.Length == 0) return "(empty file)";
        var sb = new StringBuilder();
        sb.AppendLine($"Showing first {data.Length} of {totalSize:N0} bytes:");
        sb.AppendLine();

        for (int offset = 0; offset < data.Length; offset += 16)
        {
            sb.Append($"{offset:X4}: ");
            var ascii = new StringBuilder(16);
            for (int i = 0; i < 16; i++)
            {
                if (offset + i < data.Length)
                {
                    byte b = data[offset + i];
                    sb.Append($"{b:X2} ");
                    ascii.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
                }
                else
                {
                    sb.Append("   ");
                }
                if (i == 7) sb.Append(' ');
            }
            sb.Append(" | ");
            sb.AppendLine(ascii.ToString());
        }

        return sb.ToString();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        _lookupCts?.Cancel();
        _lookupCts?.Dispose();
        _lookupService.Dispose();
    }
}

