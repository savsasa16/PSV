using System.Windows;
using System.Windows.Threading;
using PsvPrint.Host.Discovery;
using PsvPrint.Host.Jobs;
using PsvPrint.Host.Printing;
using PsvPrint.Protocol;

namespace PsvPrint.Host;
public partial class MainWindow : Window
{
    public bool SetupReady => !string.IsNullOrWhiteSpace(_controller.PrinterName) && _hostOnline;

    public PsvPrint.Desktop.WizardStep[] SetupSteps() => new[]
    {
        new PsvPrint.Desktop.WizardStep(PsvPrint.Desktop.UiLanguage.Get("T143"), PsvPrint.Desktop.UiLanguage.Get("T141"), () =>
        {
            ((PsvPrint.Desktop.DesktopApp)Application.Current).ShowMain();
            return Task.CompletedTask;
        }, () => !string.IsNullOrWhiteSpace(_controller.PrinterName) && _hostOnline, PsvPrint.Desktop.UiLanguage.Get("T147")),
        new PsvPrint.Desktop.WizardStep(PsvPrint.Desktop.UiLanguage.Get("T011"), PsvPrint.Desktop.UiLanguage.Get("T161"), () =>
        {
            ((PsvPrint.Desktop.DesktopApp)Application.Current).ShowMain();
            return Task.CompletedTask;
        }, () => true, "")
    };
    private readonly HostController _controller;
    private readonly HostHttpServer _server;
    private readonly RelayPrintManager _relayManager;
    private readonly DispatcherTimer _pairingTimer;
    private HostAdvertiser? _advertiser;
    private bool _hostOnline;
    private bool _initializing;
    private bool _shutdownStarted;
    private readonly HashSet<Guid> _notifiedRequests = new();
    public MainWindow()
    {
        InitializeComponent();
        _controller = new HostController();
        _server = new HostHttpServer(_controller);
        _relayManager = new RelayPrintManager(_controller, _controller.PrintQueue);
        _controller.ClientPaired += _ => Dispatcher.Invoke(() =>
        {
            RefreshClients();
            _relayManager.Refresh();
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T048"));
        });
        _controller.Approvals.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshRequests();
            var pending = _controller.Approvals.GetPending();
            _notifiedRequests.IntersectWith(pending.Select(item => item.Id));
            var unseen = pending.LastOrDefault(item => !_notifiedRequests.Contains(item.Id));
            if (unseen is not null)
            {
                PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T087", pending.Count));
                WorkspaceTabs.SelectedIndex = 0;
                ConnectionRequestsCard.BringIntoView();
                _notifiedRequests.UnionWith(pending.Select(item => item.Id));
                ((PsvPrint.Desktop.DesktopApp)Application.Current).Notify(PsvPrint.Desktop.UiLanguage.Get("T043"), unseen.Request.DeviceName + PsvPrint.Desktop.UiLanguage.Get("T005"));
            }
        });
        FingerprintText.Text = FormatFingerprint(_controller.CertificateThumbprint);
        RelayUrlTextBox.Text = _controller.RelayUrl;
        RefreshRequests();
        _pairingTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _pairingTimer.Tick += (_, _) => RefreshRequests();
        _pairingTimer.Start();
        Loaded += async (sender, args) =>
        {
            await StartOnceAsync(sender, args);
        };
        Activated += (_, _) =>
        {
            if (_controller.Approvals.GetPending().Count > 0)
            {
                WorkspaceTabs.SelectedIndex = 0;
                ConnectionRequestsCard.BringIntoView();
            }
        };
        Closing += MainWindow_Closing;
    }

    private bool _loadedOnce;
    private async Task StartOnceAsync(object sender, RoutedEventArgs e)
    {
        if (_loadedOnce)
            return;
        _loadedOnce = true;
        _initializing = true;
        try
        {
            var printers = _controller.PrintQueue.GetInstalledPrinters();
            PrinterComboBox.ItemsSource = printers;
            PrinterComboBox.SelectedItem = printers.FirstOrDefault(printer => string.Equals(printer.Name, _controller.PrinterName, StringComparison.OrdinalIgnoreCase)) ?? printers.FirstOrDefault(printer => printer.IsDefault) ?? printers.FirstOrDefault();
            if (PrinterComboBox.SelectedItem is PrinterOption selected)
                _controller.SelectPrinter(selected.Name);
            await _server.StartAsync();
            _hostOnline = true;
            _advertiser = new HostAdvertiser(_controller.HostId, ProtocolConstants.HostPort, _controller.CertificateThumbprint);
            _advertiser.Start();
            _relayManager.Refresh();
            PsvPrint.Desktop.UiLanguage.Bind(HostStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T115", ProtocolConstants.HostPort));
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T010"));
            RefreshClients();
        }
        catch (Exception exception)
        {
            PsvPrint.Desktop.UiLanguage.Bind(HostStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T133"));
            FooterStatusText.Text = exception.Message;
        }
        finally
        {
            _initializing = false;
        }
    }

    private void PrinterComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_initializing && PrinterComboBox.SelectedItem is PrinterOption printer)
        {
            _controller.SelectPrinter(printer.Name);
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T148", printer.Name));
        }
    }

    private void RevokeClientButton_Click(object sender, RoutedEventArgs e)
    {
        if (ClientsListBox.SelectedItem is not HostClientRecord client)
        {
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T134"));
            return;
        }

        _controller.RevokeClient(client.Identity.DeviceId);
        _relayManager.Refresh();
        RefreshClients();
        PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T094", client.Identity.DeviceId));
    }

    private void SaveRelayButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _controller.SetRelayUrl(RelayUrlTextBox.Text);
            _relayManager.Refresh();
            PsvPrint.Desktop.UiLanguage.Bind(RelayStatusText, System.Windows.Controls.TextBlock.TextProperty, () => string.IsNullOrWhiteSpace(_controller.RelayUrl) ? PsvPrint.Desktop.UiLanguage.Get("T078") : PsvPrint.Desktop.UiLanguage.Get("T027"));
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T073"));
        }
        catch (Exception exception)
        {
            RelayStatusText.Text = exception.Message;
        }
    }

    private void RefreshRequests()
    {
        var selectedId = (PendingRequestsListBox.SelectedItem as PsvPrint.Host.Pairing.PendingConnection)?.Id;
        var requests = _controller.Approvals.GetPending();
        PendingRequestsListBox.ItemsSource = requests;
        PendingRequestsListBox.SelectedItem = requests.FirstOrDefault(item => item.Id == selectedId) ?? requests.FirstOrDefault();
        PsvPrint.Desktop.UiLanguage.Bind(PendingCountText, System.Windows.Controls.TextBlock.TextProperty, () => requests.Count == 0 ? PsvPrint.Desktop.UiLanguage.Get("T096") : PsvPrint.Desktop.UiLanguage.Get("T018", requests.Count));
    }

    private void ApproveRequestButton_Click(object sender, RoutedEventArgs e) => ResolveRequest(true);
    private void RejectRequestButton_Click(object sender, RoutedEventArgs e) => ResolveRequest(false);
    private void ResolveRequest(bool approved)
    {
        if (PendingRequestsListBox.SelectedItem is not PsvPrint.Host.Pairing.PendingConnection request)
        {
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T149"));
            return;
        }

        try
        {
            var resolved = _controller.ResolveConnection(request.Id, approved);
            RefreshRequests();
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => !resolved ? PsvPrint.Desktop.UiLanguage.Get("T041") : approved ? PsvPrint.Desktop.UiLanguage.Get("T111", request.Request.DeviceName) : PsvPrint.Desktop.UiLanguage.Get("T076", request.Request.DeviceName));
        }
        catch (Exception ex)
        {
            PsvPrint.Desktop.UiLanguage.Bind(FooterStatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T072") + ex.Message);
        }
    }

    private void RefreshClients() => ClientsListBox.ItemsSource = _controller.Clients.ToArray();
    private static string FormatFingerprint(string value) => string.Join(' ', Enumerable.Range(0, (value.Length + 3) / 4).Select(index => value.Substring(index * 4, Math.Min(4, value.Length - index * 4))));
    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!((PsvPrint.Desktop.DesktopApp)Application.Current).ExitRequested)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (_shutdownStarted)
            return;
        e.Cancel = true;
        _shutdownStarted = true;
        _pairingTimer.Stop();
        _advertiser?.Dispose();
        await _relayManager.DisposeAsync();
        await _server.DisposeAsync();
        Close();
    }
}

