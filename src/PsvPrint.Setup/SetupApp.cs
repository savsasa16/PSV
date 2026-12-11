using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PsvPrint.Desktop;
#if HOST
using RoleWindow = PsvPrint.Host.MainWindow;
#else
using RoleWindow = PsvPrint.Client.MainWindow;

#endif
namespace PsvPrint.Setup;
public sealed class SetupApp : DesktopApp
{
#if HOST
    protected override string Role => "Host";
#else
    protected override string Role => "Client";

#endif
    protected override Window CreateWindow() => new RoleWindow();
    protected override WizardStep[] CreateSteps() => Array.Empty<WizardStep>();
    [STAThread]
    public static void Main() => new SetupApp().Run();
    private RoleWindow? configuration;
    private bool busy;
    protected override void OnStartup(StartupEventArgs e)
    {
        DesktopTheme.Apply(this);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var shell = new Window
        {
            Title = "PSV " + Role + " Setup",
            Width = 1140,
            Height = 880,
            MinWidth = 980,
            MinHeight = 740,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        MainWindow = shell;
        var layout = new DockPanel
        {
            Margin = new Thickness(24)
        };
        var heading = new TextBlock
        {
            Text = "PSV Print / " + Role + " Setup",
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = System.Windows.Media.Brushes.White
        };
        var header = new Border
        {
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(18, 45, 54)),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(24, 18, 24, 18),
            Margin = new Thickness(0, 0, 0, 20),
            Child = heading
        };
        var headerGrid = new Grid();
        header.Child = null;
        heading.Margin = new Thickness(0, 0, 130, 0);
        headerGrid.Children.Add(heading);
        headerGrid.Children.Add(new LanguagePicker { VerticalAlignment = VerticalAlignment.Center });
        header.Child = headerGrid;
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 12)
        };
        var next = PsvPrint.Desktop.UiLanguage.Bind(new Button { Content = PsvPrint.Desktop.UiLanguage.Get("T064"), Padding = new Thickness(20, 12, 20, 12), HorizontalAlignment = HorizontalAlignment.Right }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T064"));
        footer.Children.Add(status);
        footer.Children.Add(next);
        var area = new ContentControl();
        layout.Children.Add(area);
        var welcome = new StackPanel();
        welcome.Children.Add(PsvPrint.Desktop.UiLanguage.Bind(new TextBlock { Text = PsvPrint.Desktop.UiLanguage.Get("T034"), FontSize = 17, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 24) }, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T034")));
        welcome.Children.Add(PsvPrint.Desktop.UiLanguage.Bind(new TextBlock { Text = PsvPrint.Desktop.UiLanguage.Get("T162") }, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T162")));
        var path = new TextBox
        {
            Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PsvRemotePrint", Role),
            Margin = new Thickness(0, 8, 0, 18),
            Padding = new Thickness(8)
        };
        welcome.Children.Add(path);
        var browse = PsvPrint.Desktop.UiLanguage.Bind(new Button { Content = PsvPrint.Desktop.UiLanguage.Get("T155"), Style = (Style)FindResource("Secondary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 20) }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T155"));
        browse.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                InitialDirectory = path.Text,
                Description = PsvPrint.Desktop.UiLanguage.Get("T153") + Role
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                path.Text = dialog.SelectedPath;
        };
        welcome.Children.Add(browse);
        var personalFolder = PsvPrint.Desktop.UiLanguage.Bind(new Button { Content = PsvPrint.Desktop.UiLanguage.Get("T163"), Style = (Style)FindResource("Secondary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T163"));
        personalFolder.Click += (_, _) =>
        {
            path.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PSVPrint-" + Role + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            PsvPrint.Desktop.UiLanguage.Bind(status, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T154"));
        };
        welcome.Children.Add(personalFolder);
        var startup = PsvPrint.Desktop.UiLanguage.Bind(new CheckBox { Content = PsvPrint.Desktop.UiLanguage.Get("T124"), IsChecked = true, Margin = new Thickness(0, 0, 0, 16) }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T124"));
        welcome.Children.Add(startup);
        welcome.Children.Add(PsvPrint.Desktop.UiLanguage.Bind(new TextBlock { Text = PsvPrint.Desktop.UiLanguage.Get("T038"), TextWrapping = TextWrapping.Wrap }, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T038")));
        area.Content = new Border
        {
            Style = (Style)FindResource("Card"),
            Child = welcome
        };
        shell.Content = layout;
        string? installed = null;
        Func<string> phase = () => PsvPrint.Desktop.UiLanguage.Get("T121");
        next.Click += async (_, _) =>
        {
            if (busy)
                return;
            busy = true;
            next.IsEnabled = false;
            try
            {
                if (configuration is null)
                {
                    if (Process.GetProcessesByName("PsvPrint." + Role).Length > 0)
                        throw new InvalidOperationException("PSV " + Role + PsvPrint.Desktop.UiLanguage.Get("T006"));
                    installed = Path.GetFullPath(path.Text.Trim());
                    if (!Path.IsPathFullyQualified(path.Text.Trim()))
                        throw new InvalidOperationException(PsvPrint.Desktop.UiLanguage.Get("T101"));
                    PsvPrint.Desktop.UiLanguage.Bind(status, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T025"));
                    phase = () => PsvPrint.Desktop.UiLanguage.Get("T040");
                    await Task.Run(() =>
                    {
                        using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.zip")!;
                        InstallerFiles.Install(payload, installed);
                    });
                    phase = () => PsvPrint.Desktop.UiLanguage.Get("T126") + Role;
                    configuration = new RoleWindow();
#if !HOST
                    configuration.SetupScriptDirectory = installed;
#endif
                    // Start the normal backend once, then embed its settings in Setup.
                    configuration.ShowInTaskbar = false;
                    configuration.Opacity = 0;
                    configuration.Show();
                    configuration.Hide();
                    var controls = configuration.Content;
                    configuration.Content = null;
                    area.Content = controls;
                    PsvPrint.Desktop.UiLanguage.Bind(heading, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T035") + Role);
                    PsvPrint.Desktop.UiLanguage.Bind(status, System.Windows.Controls.TextBlock.TextProperty, () => Role == "Host" ? PsvPrint.Desktop.UiLanguage.Get("T142") : PsvPrint.Desktop.UiLanguage.Get("T049"));
                    PsvPrint.Desktop.UiLanguage.Bind(next, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T159"));
                }
                else
                {
                    if (!configuration.SetupReady)
                        throw new InvalidOperationException(Role == "Host" ? PsvPrint.Desktop.UiLanguage.Get("T146") : PsvPrint.Desktop.UiLanguage.Get("T053"));
                    var executable = Path.Combine(installed!, "PsvPrint." + Role + ".exe");
                    using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    {
                        if (startup.IsChecked == true)
                            key.SetValue("PsvRemotePrint." + Role, "\"" + executable + "\" --tray");
                        else
                            key.DeleteValue("PsvRemotePrint." + Role, false);
                    }

                    var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsvRemotePrint");
                    Directory.CreateDirectory(settings);
                    File.WriteAllText(Path.Combine(settings, Role + "-setup.done"), "1");
                    var shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PSV " + Role + ".lnk");
                    var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
                    dynamic shortcutShell = Activator.CreateInstance(shellType)!;
                    dynamic shortcut = shortcutShell.CreateShortcut(shortcutPath);
                    shortcut.TargetPath = executable;
                    shortcut.WorkingDirectory = installed;
                    shortcut.Save();
                    await StopConfiguration();
                    Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = installed! });
                    Shutdown();
                }
            }
            catch (Exception ex)
            {
                string? logPath = null;
                try
                {
                    var logFolder = Path.Combine(Path.GetTempPath(), "PsvRemotePrint-Setup");
                    Directory.CreateDirectory(logFolder);
                    logPath = Path.Combine(logFolder, Role + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                    File.WriteAllText(logPath, "Step: " + phase() + "\nDestination: " + installed + "\n" + ex);
                }
                catch
                { /* Keep the original error visible if logging is unavailable. */
                }

                PsvPrint.Desktop.UiLanguage.Bind(status, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T037") + phase() + "\n" + ex.Message + (logPath is null ? "" : PsvPrint.Desktop.UiLanguage.Get("T002") + logPath));
            }
            finally
            {
                busy = false;
                next.IsEnabled = true;
            }
        };
        shell.Closing += async (_, args) =>
        {
            if (ExitRequested)
                return;
            args.Cancel = true;
            if (busy)
                return;
            if (configuration is not null && MessageBox.Show(PsvPrint.Desktop.UiLanguage.Get("T077"), "PSV Setup", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            await StopConfiguration();
            Shutdown();
        };
        shell.Show();
    }

    private async Task StopConfiguration()
    {
        ExitRequested = true;
        if (configuration is null)
            return;
        var completion = new TaskCompletionSource();
        configuration.Closed += (_, _) => completion.TrySetResult();
        configuration.Close();
        await completion.Task;
    }
}


