using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using PsvPrint.Client.Discovery;
using PsvPrint.Client.Printing;
using PsvPrint.Protocol;

namespace PsvPrint.Client;
public partial class MainWindow : Window
{
    public string? SetupScriptDirectory { get; set; }
    public bool SetupReady => _queueSetupSucceeded && _state.QueueHostId is not null;

    private bool _queueSetupSucceeded;
    public PsvPrint.Desktop.WizardStep[] SetupSteps() => new[]
    {
        new PsvPrint.Desktop.WizardStep(PsvPrint.Desktop.UiLanguage.Get("T138"), PsvPrint.Desktop.UiLanguage.Get("T128"), () =>
        {
            ((PsvPrint.Desktop.DesktopApp)Application.Current).ShowMain();
            return Task.CompletedTask;
        }, () => PairedHostsComboBox.SelectedItem is PairedHostRecord, PsvPrint.Desktop.UiLanguage.Get("T051")),
        new PsvPrint.Desktop.WizardStep(PsvPrint.Desktop.UiLanguage.Get("T063"), PsvPrint.Desktop.UiLanguage.Get("T060"), SetupQueueAsync, () => _queueSetupSucceeded, PsvPrint.Desktop.UiLanguage.Get("T020"))
    };
    private readonly ClientStateStore _store = new();
    private readonly PairingClient _pairingClient = new();
    private readonly PrintJobSender _jobSender = new();
    private readonly HostDiscovery _discovery = new();
    private readonly List<HostEndpoint> _foundHosts = new();
    private ClientState _state;
    private string? _selectedFile;
    private CancellationTokenSource? _connectionCancellation;
    private bool _updatingControls;
    private bool _shutdownStarted;
    private NamedPipePrintReceiver? _pipeReceiver;
    public MainWindow()
    {
        InitializeComponent();
        _state = _store.LoadOrCreate();
        PairedHostsComboBox.ItemsSource = _state.Hosts;
        if (_state.Hosts.Count > 0)
            PairedHostsComboBox.SelectedItem = _state.Hosts.FirstOrDefault(host => host.HostId == _state.QueueHostId) ?? _state.Hosts[0];
        UpdateQueueDestination();
        _discovery.HostFound += endpoint => Dispatcher.Invoke(() => UpsertDiscoveredHost(endpoint));
        _discovery.HostLost += hostId => Dispatcher.Invoke(() => RemoveDiscoveredHost(hostId));
        bool loadedOnce = false;
        Loaded += (_, _) =>
        {
            if (loadedOnce)
                return;
            loadedOnce = true;
            try
            {
                _discovery.Start();
            }
            catch (Exception exception)
            {
                PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T131", exception.Message));
            }

            _pipeReceiver = new NamedPipePrintReceiver(SubmitLocalQueueJobAsync, message => Dispatcher.BeginInvoke(() => StatusText.Text = message));
            _pipeReceiver.Start();
        };
        Closing += MainWindow_Closing;
    }

    private void UpsertDiscoveredHost(HostEndpoint endpoint)
    {
        var index = _foundHosts.FindIndex(host => host.HostId == endpoint.HostId);
        if (index >= 0)
            _foundHosts[index] = endpoint;
        else
            _foundHosts.Add(endpoint);
        DiscoveredHostsListBox.ItemsSource = null;
        DiscoveredHostsListBox.ItemsSource = _foundHosts.ToArray();
        if (DiscoveredHostsListBox.SelectedItem is null && _foundHosts.Count == 1)
            DiscoveredHostsListBox.SelectedIndex = 0;
    }

    private void RemoveDiscoveredHost(string hostId)
    {
        _foundHosts.RemoveAll(host => host.HostId == hostId);
        DiscoveredHostsListBox.ItemsSource = null;
        DiscoveredHostsListBox.ItemsSource = _foundHosts.ToArray();
        PsvPrint.Desktop.UiLanguage.Bind(SelectedFingerprintText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T139"));
    }

    private void DiscoveredHostsListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (DiscoveredHostsListBox.SelectedItem is HostEndpoint endpoint)
        {
            SelectedFingerprintText.Text = FormatFingerprint(endpoint.CertificateThumbprint);
        }
    }

    private async void PairButton_Click(object sender, RoutedEventArgs e)
    {
        if (DiscoveredHostsListBox.SelectedItem is not HostEndpoint endpoint)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T137"));
            return;
        }

        if (_connectionCancellation is not null)
            return;
        _connectionCancellation = new CancellationTokenSource();
        RequestConnectionButton.IsEnabled = false;
        CancelConnectionButton.Visibility = Visibility.Visible;
        var phase = PsvPrint.Desktop.UiLanguage.Get("T055");
        try
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T023"));
            var info = await _pairingClient.GetHostInformationAsync(endpoint, _connectionCancellation.Token);
            var identity = new DeviceIdentity(_state.DeviceId, _state.SigningPublicKey, _state.AgreementPublicKey);
            phase = PsvPrint.Desktop.UiLanguage.Get("T100");
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T106", info.HostName));
            var response = await _pairingClient.RequestConnectionAsync(endpoint, Environment.MachineName, identity, _connectionCancellation.Token);
            if (response.HostId != info.HostId || response.HostAgreementPublicKey != info.AgreementPublicKey)
            {
                throw new InvalidOperationException("Host identity changed during pairing. Retry after checking the fingerprint.");
            }

            var relayUrl = RelayUrlTextBox.Text.Trim().TrimEnd('/');
            if (relayUrl.Length > 0 && (!Uri.TryCreate(relayUrl, UriKind.Absolute, out var relayUri) || relayUri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(PsvPrint.Desktop.UiLanguage.Get("T015"));
            }

            var saved = new PairedHostRecord(info.HostId, info.HostName, endpoint.Address.ToString(), endpoint.Port, endpoint.CertificateThumbprint, response.HostAgreementPublicKey, response.PairToken!, relayUrl, DateTimeOffset.UtcNow);
            _state = _state with
            {
                Hosts = _state.Hosts.Where(host => host.HostId != saved.HostId).Append(saved).ToArray()
            };
            _store.Save(_state);
            PairedHostsComboBox.ItemsSource = _state.Hosts;
            PairedHostsComboBox.SelectedItem = saved;
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T050", info.HostName));
            UpdateQueueDestination();
            WorkspaceTabs.SelectedIndex = 0;
        }
        catch (OperationCanceledException)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T092"));
        }
        catch (Exception exception)
        {
            StatusText.Text = $"{phase}: {FormatExceptionChain(exception)}";
        }
        finally
        {
            _connectionCancellation?.Dispose();
            _connectionCancellation = null;
            RequestConnectionButton.IsEnabled = true;
            CancelConnectionButton.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelConnectionButton_Click(object sender, RoutedEventArgs e) => _connectionCancellation?.Cancel();
    private void PairedHostsComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_updatingControls || PairedHostsComboBox.SelectedItem is not PairedHostRecord host)
            return;
        _updatingControls = true;
        RelayUrlTextBox.Text = host.RelayUrl;
        _updatingControls = false;
    }

    private void UpdateQueueDestination()
    {
        var target = _state.Hosts.FirstOrDefault(host => host.HostId == _state.QueueHostId);
        PsvPrint.Desktop.UiLanguage.Bind(QueueDestinationText, System.Windows.Controls.TextBlock.TextProperty, () => target is null ? PsvPrint.Desktop.UiLanguage.Get("T098") : PsvPrint.Desktop.UiLanguage.Get("T044", target.HostName));
    }

    private void ForgetHostButton_Click(object sender, RoutedEventArgs e)
    {
        if (PairedHostsComboBox.SelectedItem is not PairedHostRecord host)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T136"));
            return;
        }

        var bound = _state.QueueHostId == host.HostId;
        var message = PsvPrint.Desktop.UiLanguage.Get("T090", host.HostName) + (bound ? PsvPrint.Desktop.UiLanguage.Get("T001") : "");
        if (MessageBox.Show(message, PsvPrint.Desktop.UiLanguage.Get("T088"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try
        {
            var updated = _state.WithoutHost(host.HostId);
            _store.Save(updated);
            _state = updated;
            if (bound)
                _queueSetupSucceeded = false;
            PairedHostsComboBox.ItemsSource = _state.Hosts;
            PairedHostsComboBox.SelectedItem = _state.Hosts.FirstOrDefault(item => item.HostId == _state.QueueHostId) ?? _state.Hosts.FirstOrDefault();
            if (PairedHostsComboBox.SelectedItem is null)
                RelayUrlTextBox.Clear();
            UpdateQueueDestination();
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T089", host.HostName));
        }
        catch (Exception exception)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T071", exception.Message));
        }
    }

    private void SaveRelayButton_Click(object sender, RoutedEventArgs e)
    {
        if (PairedHostsComboBox.SelectedItem is not PairedHostRecord selected)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T151"));
            return;
        }

        var relayUrl = RelayUrlTextBox.Text.Trim().TrimEnd('/');
        if (relayUrl.Length > 0 && (!Uri.TryCreate(relayUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T015"));
            return;
        }

        var updated = selected with
        {
            RelayUrl = relayUrl
        };
        _state = _state with
        {
            Hosts = _state.Hosts.Select(host => host.HostId == updated.HostId ? updated : host).ToArray()
        };
        _store.Save(_state);
        PairedHostsComboBox.ItemsSource = _state.Hosts;
        PairedHostsComboBox.SelectedItem = updated;
        PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T069"));
    }

    private void ChooseFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = PsvPrint.Desktop.UiLanguage.Get("T152"),
            Filter = "XPS document (*.xps)|*.xps",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;
        _selectedFile = dialog.FileName;
        SelectedFileText.Text = $"{Path.GetFileName(_selectedFile)}  ·  {new FileInfo(_selectedFile).Length / 1024:N0} KiB";
    }

    private async void SetupQueueButton_Click(object sender, RoutedEventArgs e) => await SetupQueueAsync();
    public async Task SetupQueueAsync()
    {
        _queueSetupSucceeded = false;
        if (PairedHostsComboBox.SelectedItem is not PairedHostRecord queueHost)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T052"));
            return;
        }

        var hostLabel = System.Text.RegularExpressions.Regex.Replace(queueHost.HostName, @"[^\p{L}\p{N}._-]", "_");
        if (string.IsNullOrWhiteSpace(hostLabel))
            hostLabel = queueHost.HostId;
        hostLabel = hostLabel[..Math.Min(128, hostLabel.Length)];
        var queueName = "PSV - " + hostLabel;
        var scriptPath = Path.Combine(SetupScriptDirectory ?? AppContext.BaseDirectory, "scripts", "Install-PSVPrintQueue.ps1");
        if (!File.Exists(scriptPath))
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T166", scriptPath));
            return;
        }

        SetupQueueButton.IsEnabled = false;
        try
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T021"));
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = AppContext.BaseDirectory
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
            startInfo.ArgumentList.Add("-HostName");
            startInfo.ArgumentList.Add(hostLabel);
            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException(PsvPrint.Desktop.UiLanguage.Get("T016"));
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T024"));
            _state = _state with
            {
                QueueHostId = null
            };
            _store.Save(_state);
            await process.WaitForExitAsync();
            if (process.ExitCode == 0)
            {
                _state = _state with
                {
                    QueueHostId = queueHost.HostId
                };
                _store.Save(_state);
            }

            UpdateQueueDestination();
            _queueSetupSucceeded = process.ExitCode == 0;
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => process.ExitCode switch
            {
                0 => PsvPrint.Desktop.UiLanguage.Get("T059", queueName, queueHost.HostName),
                3010 => PsvPrint.Desktop.UiLanguage.Get("T125"),
                _ => PsvPrint.Desktop.UiLanguage.Get("T062", process.ExitCode)});
        }
        catch (Win32Exception exception)when (exception.NativeErrorCode == 1223)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T095"));
        }
        catch (Exception exception)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T132", exception.Message));
        }
        finally
        {
            SetupQueueButton.IsEnabled = true;
        }
    }

    private async void SendDirectButton_Click(object sender, RoutedEventArgs e) => await SendAsync(useRelay: false);
    private async void SendRelayButton_Click(object sender, RoutedEventArgs e) => await SendAsync(useRelay: true);
    private async Task SendAsync(bool useRelay)
    {
        if (PairedHostsComboBox.SelectedItem is not PairedHostRecord host)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T135"));
            return;
        }

        if (_selectedFile is null)
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T156"));
            return;
        }

        try
        {
            PsvPrint.Desktop.UiLanguage.Bind(StatusText, System.Windows.Controls.TextBlock.TextProperty, () => useRelay ? PsvPrint.Desktop.UiLanguage.Get("T028") : PsvPrint.Desktop.UiLanguage.Get("T026"));
            var status = useRelay ? await _jobSender.SendRelayAsync(_selectedFile, _state, host, settings: null) : await _jobSender.SendDirectAsync(_selectedFile, _state, host, settings: null);
            StatusText.Text = $"{status.State}: {status.Message}";
        }
        catch (Exception exception)
        {
            StatusText.Text = exception.Message;
        }
    }

    private async Task<PrintJobStatus> SubmitLocalQueueJobAsync(string path, CancellationToken cancellationToken)
    {
        var selection = await Dispatcher.InvokeAsync(() => (Host: _state.Hosts.FirstOrDefault(host => host.HostId == _state.QueueHostId), State: _state));
        if (selection.Host is null)
        {
            throw new InvalidOperationException("Run queue setup for the paired Host before printing from Windows.");
        }

        var isOnLan = _discovery.Hosts.Any(endpoint => endpoint.HostId == selection.Host.HostId);
        return isOnLan ? await _jobSender.SendDirectAsync(path, selection.State, selection.Host, settings: null, cancellationToken) : await _jobSender.SendRelayAsync(path, selection.State, selection.Host, settings: null, cancellationToken);
    }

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
        _connectionCancellation?.Cancel();
        _discovery.Dispose();
        if (_pipeReceiver is not null)
            await _pipeReceiver.DisposeAsync();
        Close();
    }

    private static string FormatFingerprint(string value) => string.Join(' ', Enumerable.Range(0, (value.Length + 3) / 4).Select(index => value.Substring(index * 4, Math.Min(4, value.Length - index * 4))));
    private static string FormatExceptionChain(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            messages.Add($"{current.GetType().Name}: {current.Message}");
        }

        return string.Join(" → ", messages);
    }
}
