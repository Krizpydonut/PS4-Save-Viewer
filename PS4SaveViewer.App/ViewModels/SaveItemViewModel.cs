using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS4SaveViewer.Core.Models;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App.ViewModels;

public sealed class SaveItemViewModel : INotifyPropertyChanged
{
    private ImageSource? _iconImage;
    private string _userNote = string.Empty;
    private SaveSyncInfo? _syncInfo;

    public SaveItemViewModel(SaveItem model)
    {
        Model = model;
        LoadIconImage();
    }

    public SaveItem Model { get; }

    public string Id => Model.Id;
    public SaveFormat Format => Model.Format;
    public string TitleId => Model.TitleId;
    public string GameName => Model.DisplayTitle;
    public string SfoMainTitle => string.IsNullOrWhiteSpace(Model.SfoMainTitle) ? "-" : Model.SfoMainTitle;
    public string Subtitle => Model.Subtitle;
    public string DisplaySubtitle => Model.DisplaySubtitle;
    public string Detail => string.IsNullOrWhiteSpace(Model.Detail) ? "-" : Model.Detail;
    public string RegionCode => Model.RegionCode;
    public string RegionDisplay => Model.RegionDisplay;
    public string DiscRegionCode => Model.DiscRegionCode;
    public string ContentId => string.IsNullOrWhiteSpace(Model.ContentId) ? "Unavailable (offline / not in update XML)" : Model.ContentId!;
    public string LatestPatchVersion => string.IsNullOrWhiteSpace(Model.LatestPatchVersion) ? "-" : Model.LatestPatchVersion!;
    public string MetadataSource => Model.MetadataSource;
    public string AccountId => Model.AccountId;
    public string AccountIdSource => Model.AccountIdSource;
    public string SaveDirectoryName => Model.SaveDirectoryName;
    public string FormattedSize => $"{Model.FormattedSize} ({Model.TotalSizeBytes:N0} B)";
    public string CompactSize => Model.FormattedSize;
    public string LastModifiedLocal => Model.LastModifiedLocal;
    public string SavePath => Model.SavePath;
    public string FormatLabel => Model.FormatLabel;
    public string FormatBadge => Model.FormatBadge;
    public bool IsEncrypted => Model.IsEncrypted;
    public string Notes => Model.Notes;

    public SfoDocument? SfoDocument => Model.SfoDocument;
    public SealedKeyInfo? SealedKey => Model.SealedKey;
    public IReadOnlyList<SfoEntry> SfoEntries => Model.SfoDocument?.Entries ?? Array.Empty<SfoEntry>();
    public IReadOnlyList<SaveFileEntry> Files => Model.Files;

    public bool HasSfo => Model.SfoDocument is not null;
    public bool HasSealedKey => Model.SealedKey is not null;
    public bool CanOpenInExplorer => !Model.SavePath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);
    public bool CanSendToFakeUsb => Model.CanSendToFakeUsb;
    public bool CanDownloadFromPs4 => Model.CanDownloadFromPs4;
    public bool CanDecryptWithPayload => Model.CanDecryptWithPayload;
    public bool CanDeleteSave => Model.CanDelete;
    public string DeleteToolTip => CanDeleteSave
        ? "Permanently delete this save"
        : "Delete is supported for Fake USB and local saves. Use PS4 Save Management or Apollo for internal HDD saves.";

    public string UserNote
    {
        get => _userNote;
        set
        {
            string val = value ?? string.Empty;
            if (_userNote == val) return;
            _userNote = val;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUserNote));
        }
    }

    public bool HasUserNote => !string.IsNullOrWhiteSpace(_userNote);

    public SaveSyncInfo? SyncInfo
    {
        get => _syncInfo;
        set
        {
            _syncInfo = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSyncBadge));
            OnPropertyChanged(nameof(SyncBadgeText));
            OnPropertyChanged(nameof(SyncDetailText));
            OnPropertyChanged(nameof(SyncBadgeBackground));
            OnPropertyChanged(nameof(SyncBadgeForeground));
        }
    }

    public bool HasSyncBadge => _syncInfo is not null && _syncInfo.Status != SaveSyncStatus.None;
    public string SyncBadgeText => _syncInfo?.BadgeText ?? string.Empty;
    public string SyncDetailText => _syncInfo?.DetailText ?? string.Empty;

    public Brush SyncBadgeBackground => LookupBrush(_syncInfo?.Status switch
    {
        SaveSyncStatus.Synced => "BadgeDecryptedBg",
        SaveSyncStatus.NewerOnPs4 => "BadgeUsBg",
        SaveSyncStatus.NewerOnPc => "BadgeAsBg",
        SaveSyncStatus.NotBackedUp => "BadgeEncryptedBg",
        _ => "BadgeNeutralBg"
    });

    public Brush SyncBadgeForeground => LookupBrush(_syncInfo?.Status switch
    {
        SaveSyncStatus.Synced => "BadgeDecryptedFg",
        SaveSyncStatus.NewerOnPs4 => "BadgeUsFg",
        SaveSyncStatus.NewerOnPc => "BadgeAsFg",
        SaveSyncStatus.NotBackedUp => "BadgeEncryptedFg",
        _ => "BadgeNeutralFg"
    });

    public string SfoHeaderSummary => Model.SfoDocument is null
        ? "No PARAM.SFO present (encrypted USB save or key-only item)."
        : $"Version {Model.SfoDocument.VersionFormatted} • {Model.SfoDocument.Entries.Count} entries • KeyTable @ 0x{Model.SfoDocument.KeyTableOffset:X} • DataTable @ 0x{Model.SfoDocument.DataTableOffset:X}";

    public string AllocatedBlocksText
    {
        get
        {
            var blocks = Model.SfoDocument?.SaveDataBlocks;
            if (!blocks.HasValue) return "-";
            double mb = blocks.Value * 32768.0 / (1024.0 * 1024.0);
            return $"{blocks.Value:N0} blocks ({mb:F2} MB)";
        }
    }

    public string SaveListParamText
    {
        get
        {
            var val = Model.SfoDocument?.GetUInt32("SAVEDATA_LIST_PARAM");
            return val.HasValue ? $"{val.Value} (0x{val.Value:X8})" : "-";
        }
    }

    public Brush RegionBadgeBackground => LookupBrush(RegionCode switch
    {
        "US" => "BadgeUsBg",
        "EU" => "BadgeEuBg",
        "JP" => "BadgeJpBg",
        "AS" => "BadgeAsBg",
        "KR" => "BadgeKrBg",
        "CN" => "BadgeCnBg",
        _ => "BadgeNeutralBg"
    });

    public Brush RegionBadgeForeground => LookupBrush(RegionCode switch
    {
        "US" => "BadgeUsFg",
        "EU" => "BadgeEuFg",
        "JP" => "BadgeJpFg",
        "AS" => "BadgeAsFg",
        "KR" => "BadgeKrFg",
        "CN" => "BadgeCnFg",
        _ => "BadgeNeutralFg"
    });

    public Brush FormatBadgeBackground => LookupBrush(IsEncrypted ? "BadgeEncryptedBg" : "BadgeDecryptedBg");

    public Brush FormatBadgeForeground => LookupBrush(IsEncrypted ? "BadgeEncryptedFg" : "BadgeDecryptedFg");

    private static Brush LookupBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

    public void RefreshThemeBrushes()
    {
        OnPropertyChanged(nameof(RegionBadgeBackground));
        OnPropertyChanged(nameof(RegionBadgeForeground));
        OnPropertyChanged(nameof(FormatBadgeBackground));
        OnPropertyChanged(nameof(FormatBadgeForeground));
        OnPropertyChanged(nameof(SyncBadgeBackground));
        OnPropertyChanged(nameof(SyncBadgeForeground));
    }

    public ImageSource? IconImage
    {
        get => _iconImage;
        private set
        {
            _iconImage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasIcon));
        }
    }

    public bool HasIcon => IconImage is not null;

    public void RefreshMetadataBindings()
    {
        LoadIconImage();
        OnPropertyChanged(nameof(GameName));
        OnPropertyChanged(nameof(SfoMainTitle));
        OnPropertyChanged(nameof(RegionCode));
        OnPropertyChanged(nameof(RegionDisplay));
        OnPropertyChanged(nameof(DiscRegionCode));
        OnPropertyChanged(nameof(ContentId));
        OnPropertyChanged(nameof(LatestPatchVersion));
        OnPropertyChanged(nameof(MetadataSource));
        OnPropertyChanged(nameof(RegionBadgeBackground));
        OnPropertyChanged(nameof(RegionBadgeForeground));
        OnPropertyChanged(nameof(DisplaySubtitle));
    }

    private void LoadIconImage()
    {
        if (string.IsNullOrWhiteSpace(Model.IconPath) || !File.Exists(Model.IconPath))
        {
            IconImage = null;
            return;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(Model.IconPath);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            IconImage = bmp;
        }
        catch
        {
            IconImage = null;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

