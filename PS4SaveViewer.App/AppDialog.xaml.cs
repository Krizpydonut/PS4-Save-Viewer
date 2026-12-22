using System.Windows;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;

namespace PS4SaveViewer.App;

public enum AppDialogKind
{
    Info,
    Warning,
    Danger,
    Question
}

public partial class AppDialog : Window
{
    private AppDialog(
        Window? owner,
        string title,
        string message,
        AppDialogKind kind,
        string primaryText,
        string? secondaryText)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        if (owner is not null && owner.IsVisible)
            Owner = owner;
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Title = title;
        HeadingText.Text = title;
        BodyText.Text = message;

        PrimaryButton.Content = primaryText;
        if (!string.IsNullOrEmpty(secondaryText))
        {
            SecondaryButton.Content = secondaryText;
            SecondaryButton.Visibility = Visibility.Visible;
            SecondaryButton.IsCancel = true;
        }
        else
        {
            PrimaryButton.IsDefault = true;
            PrimaryButton.IsCancel = true;
        }

        ApplyKindVisuals(kind);
    }

    private void ApplyKindVisuals(AppDialogKind kind)
    {
        switch (kind)
        {
            case AppDialogKind.Danger:
                IconGlyph.Text = "!";
                SetBadge("BadgeCnBg", "BadgeCnFg");
                PrimaryButton.Style = Application.Current?.TryFindResource("DangerButtonStyle") as Style
                    ?? PrimaryButton.Style;
                SecondaryButton.IsDefault = true;
                break;

            case AppDialogKind.Warning:
                IconGlyph.Text = "!";
                SetBadge("BadgeEncryptedBg", "BadgeEncryptedFg");
                break;

            case AppDialogKind.Question:
                IconGlyph.Text = "?";
                SetBadge("AccentSoftBrush", "AccentBrush");
                PrimaryButton.IsDefault = true;
                break;

            default:
                IconGlyph.Text = "i";
                SetBadge("AccentSoftBrush", "AccentBrush");
                PrimaryButton.IsDefault = true;
                break;
        }
    }

    private void SetBadge(string bgKey, string fgKey)
    {
        IconBadge.Background = Application.Current?.TryFindResource(bgKey) as Brush ?? Brushes.Transparent;
        IconGlyph.Foreground = Application.Current?.TryFindResource(fgKey) as Brush ?? Brushes.White;
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    public static void ShowInfo(Window? owner, string title, string message)
    {
        new AppDialog(owner, title, message, AppDialogKind.Info, "OK", null).ShowDialog();
    }

    public static void ShowWarning(Window? owner, string title, string message)
    {
        new AppDialog(owner, title, message, AppDialogKind.Warning, "OK", null).ShowDialog();
    }

    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        string confirmText = "Yes",
        string cancelText = "Cancel",
        bool isDanger = false)
    {
        var kind = isDanger ? AppDialogKind.Danger : AppDialogKind.Question;
        return new AppDialog(owner, title, message, kind, confirmText, cancelText).ShowDialog() == true;
    }
}
