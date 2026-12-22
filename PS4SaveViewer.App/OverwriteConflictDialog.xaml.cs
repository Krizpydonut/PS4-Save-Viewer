using System.Windows;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.App.ViewModels;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public enum OverwriteDecision
{
    Cancel,
    SkipExisting,
    OverwriteAll
}

public sealed class OverwriteConflictItem
{
    public OverwriteConflictItem(
        SaveItemViewModel incoming,
        SaveItemViewModel existing,
        string targetFolderName,
        bool isCompact)
    {
        Incoming = incoming;
        Existing = existing;
        TargetFolderName = targetFolderName;
        IsCompact = isCompact;

        var incomingUtc = incoming.Model.LastModifiedUtc;
        var existingUtc = existing.Model.LastModifiedUtc;

        if (incomingUtc == DateTime.MinValue || existingUtc == DateTime.MinValue)
        {
            DeltaBadgeText = "Folder exists on PS4";
            DeltaBadgeBackground = LookupBrush("BadgeNeutralBg");
            DeltaBadgeForeground = LookupBrush("BadgeNeutralFg");
        }
        else
        {
            double diffSeconds = (incomingUtc - existingUtc).TotalSeconds;
            if (Math.Abs(diffSeconds) <= 120)
            {
                DeltaBadgeText = "Same timestamp (±2m)";
                DeltaBadgeBackground = LookupBrush("BadgeNeutralBg");
                DeltaBadgeForeground = LookupBrush("BadgeNeutralFg");
            }
            else if (diffSeconds > 120)
            {
                DeltaBadgeText = $"PC save is newer ({FormatDelta(TimeSpan.FromSeconds(diffSeconds))})";
                DeltaBadgeBackground = LookupBrush("BadgeDecryptedBg");
                DeltaBadgeForeground = LookupBrush("BadgeDecryptedFg");
            }
            else
            {
                DeltaBadgeText = $"PS4 save is newer ({FormatDelta(TimeSpan.FromSeconds(-diffSeconds))})";
                DeltaBadgeBackground = LookupBrush("BadgeCnBg");
                DeltaBadgeForeground = LookupBrush("BadgeCnFg");
            }
        }
    }

    public SaveItemViewModel Incoming { get; }
    public SaveItemViewModel Existing { get; }
    public string TargetFolderName { get; }
    public bool IsCompact { get; }

    public double IconWidth => IsCompact ? 56 : 76;
    public double IconHeight => IsCompact ? 32 : 43;

    public string RemotePathLabel => $"{Ps4FtpService.FakeUsbApolloRoot}/{TargetFolderName}";
    public string DeltaBadgeText { get; }
    public Brush DeltaBadgeBackground { get; }
    public Brush DeltaBadgeForeground { get; }

    public string IncomingTimeText => $"Modified: {Incoming.LastModifiedLocal}";
    public string ExistingTimeText => $"Modified: {Existing.LastModifiedLocal}";
    public string IncomingSizeText => $"{Incoming.CompactSize} • {Incoming.Files.Count} file(s)";
    public string ExistingSizeText => $"{Existing.CompactSize} • {Existing.Files.Count} file(s)";

    private static string FormatDelta(TimeSpan span)
    {
        if (span.TotalDays >= 1) return $"+{(int)span.TotalDays}d {span.Hours}h";
        if (span.TotalHours >= 1) return $"+{(int)span.TotalHours}h {span.Minutes}m";
        return $"+{Math.Max(1, (int)span.TotalMinutes)}m";
    }

    private static Brush LookupBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;
}

public partial class OverwriteConflictDialog : Window
{
    public OverwriteDecision Decision { get; private set; } = OverwriteDecision.Cancel;

    public OverwriteConflictDialog(
        IReadOnlyList<OverwriteConflictItem> conflicts,
        bool allowSkipExisting)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        ConflictsItemsControl.ItemsSource = conflicts;

        if (conflicts.Count == 1)
        {
            HeaderTitleText.Text = "Save Already Exists on PS4 Fake USB";
            HeaderSubtitleText.Text = "Compare the incoming PC save with the existing save on PS4 before replacing it:";
            OverwriteButton.Content = "Overwrite Save";
        }
        else
        {
            HeaderTitleText.Text = $"{conflicts.Count} Saves Already Exist on PS4 Fake USB";
            HeaderSubtitleText.Text = "Review each matching folder below comparing your PC saves with the existing PS4 Fake USB saves:";
            OverwriteButton.Content = $"Overwrite All ({conflicts.Count})";
        }

        if (allowSkipExisting)
            SkipButton.Visibility = Visibility.Visible;
    }

    private void Overwrite_Click(object sender, RoutedEventArgs e)
    {
        Decision = OverwriteDecision.OverwriteAll;
        DialogResult = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        Decision = OverwriteDecision.SkipExisting;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Decision = OverwriteDecision.Cancel;
        DialogResult = false;
    }
}
