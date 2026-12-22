using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PS4SaveViewer.App.ViewModels;

public sealed class GameGroupViewModel : INotifyPropertyChanged
{
    public GameGroupViewModel(string titleId, IReadOnlyList<SaveItemViewModel> saves)
    {
        TitleId = titleId;
        Saves = saves;
    }

    public string TitleId { get; }
    public IReadOnlyList<SaveItemViewModel> Saves { get; private set; }

    private SaveItemViewModel Primary => Saves[0];

    public string GameName => Primary.GameName;
    public string RegionCode => Primary.RegionCode;
    public string RegionDisplay => Primary.RegionDisplay;
    public Brush RegionBadgeBackground => Primary.RegionBadgeBackground;
    public Brush RegionBadgeForeground => Primary.RegionBadgeForeground;

    public ImageSource? IconImage => Saves.FirstOrDefault(s => s.HasIcon)?.IconImage;
    public bool HasIcon => IconImage is not null;

    public int SaveCount => Saves.Count;
    public string SaveCountText => SaveCount == 1 ? "1 save" : $"{SaveCount} saves";
    public string HeaderSummary => $"{GameName} ({TitleId})";

    public void UpdateSaves(IReadOnlyList<SaveItemViewModel> saves)
    {
        Saves = saves;
        Refresh();
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(GameName));
        OnPropertyChanged(nameof(RegionCode));
        OnPropertyChanged(nameof(RegionDisplay));
        OnPropertyChanged(nameof(RegionBadgeBackground));
        OnPropertyChanged(nameof(RegionBadgeForeground));
        OnPropertyChanged(nameof(IconImage));
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(SaveCount));
        OnPropertyChanged(nameof(SaveCountText));
        OnPropertyChanged(nameof(HeaderSummary));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
