using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS4SaveViewer.App.Themes;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.App;

public partial class ConnectPs4Dialog : Window
{
    public sealed record AccountOption(string Label, string? UserId)
    {
        public override string ToString() => Label;
    }

    public sealed record SourceOption(string Label, Ps4ScanSource Source)
    {
        public override string ToString() => Label;
    }

    public string Host { get; private set; } = string.Empty;
    public int Port { get; private set; } = 2121;
    public string? SelectedUserId { get; private set; }
    public string SelectedAccountLabel { get; private set; } = "All Accounts";
    public Ps4ScanSource SelectedSource { get; private set; } = Ps4ScanSource.Both;

    public ConnectPs4Dialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBarTheme(this);

        AccountComboBox.ItemsSource = new List<AccountOption>
        {
            new("All Accounts", null)
        };
        AccountComboBox.SelectedIndex = 0;

        SourceComboBox.ItemsSource = new List<SourceOption>
        {
            new("Both (Console HDD + Fake USB)", Ps4ScanSource.Both),
            new("Console HDD (/user/home/)", Ps4ScanSource.HddOnly),
            new("Fake USB (/data/fakeusb/)", Ps4ScanSource.FakeUsbOnly)
        };
        SourceComboBox.SelectedIndex = 0;

        if (!string.IsNullOrWhiteSpace(ThemeManager.LastPs4Host))
            IpTextBox.Text = ThemeManager.LastPs4Host;

        PortTextBox.Text = ThemeManager.LastPs4Port > 0 ? ThemeManager.LastPs4Port.ToString() : "2121";

        ValidateInputs();
        IpTextBox.Focus();
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        ValidateInputs();
    }

    private bool ValidateInputs()
    {
        if (!IsLoaded && ConnectButton is null) return false;

        bool validIp = !string.IsNullOrWhiteSpace(IpTextBox.Text) &&
                       (IPAddress.TryParse(IpTextBox.Text.Trim(), out _) || Uri.CheckHostName(IpTextBox.Text.Trim()) != UriHostNameType.Unknown);
        bool validPort = int.TryParse(PortTextBox.Text.Trim(), out int p) && p is >= 1 and <= 65535;

        bool ok = validIp && validPort;
        ConnectButton.IsEnabled = ok;
        FindAccountsButton.IsEnabled = ok;
        return ok;
    }

    private async void FindAccounts_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInputs()) return;

        string host = IpTextBox.Text.Trim();
        int port = int.Parse(PortTextBox.Text.Trim());

        SetBusy(true, $"Connecting to {host}:{port}...");

        try
        {
            var accounts = await Ps4FtpService.DiscoverAccountsAsync(host, port);
            var options = new List<AccountOption> { new("All Accounts", null) };
            options.AddRange(accounts.Select(a => new AccountOption(a.DisplayName, a.UserId)));

            AccountComboBox.ItemsSource = options;
            AccountComboBox.SelectedIndex = 0;

            ThemeManager.SavePs4Connection(host, port);

            if (accounts.Count == 0)
            {
                SetStatus("Connected, but no user profiles were found under /user/home/.", isError: false);
            }
            else
            {
                SetStatus($"Connected! Found {accounts.Count} PS4 account(s). Select one or keep All Accounts.", isError: false);
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Could not connect to {host}:{port} — {ex.Message}", isError: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void LoadSaves_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInputs()) return;

        Host = IpTextBox.Text.Trim();
        Port = int.Parse(PortTextBox.Text.Trim());
        var accountOption = AccountComboBox.SelectedItem as AccountOption;
        SelectedUserId = accountOption?.UserId;
        SelectedAccountLabel = accountOption?.Label ?? "All Accounts";
        SelectedSource = (SourceComboBox.SelectedItem as SourceOption)?.Source ?? Ps4ScanSource.Both;

        ThemeManager.SavePs4Connection(Host, Port);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        FindAccountsButton.IsEnabled = !busy && ValidateInputs();
        ConnectButton.IsEnabled = !busy && ValidateInputs();
        IpTextBox.IsEnabled = !busy;
        PortTextBox.IsEnabled = !busy;
        AccountComboBox.IsEnabled = !busy;
        SourceComboBox.IsEnabled = !busy;

        if (!string.IsNullOrEmpty(message))
            SetStatus(message, isError: false);
    }

    private void SetStatus(string text, bool isError)
    {
        StatusText.Text = text;
        string key = isError ? "BadgeCnFg" : "TextSecondaryBrush";
        StatusText.Foreground = Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}
