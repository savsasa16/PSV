using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace PsvPrint.Desktop;
public abstract class DesktopApp : Application
{
    private Mutex? mutex;
    private bool ownsMutex;
    private EventWaitHandle? activate;
    private Forms.NotifyIcon? tray;
    private Window? wizard;
    public bool ExitRequested { get; protected set; }
    protected abstract string Role { get; }

    protected abstract Window CreateWindow();
    protected abstract WizardStep[] CreateSteps();
    private string StartupName => "PsvRemotePrint." + Role;
    private string Marker => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsvRemotePrint", Role + "-setup.done");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DesktopTheme.Apply(this);
        mutex = new Mutex(true, "Local\\" + StartupName, out ownsMutex);
        if (!ownsMutex)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting("Local\\" + StartupName + ".Activate");
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }

            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + StartupName + ".Activate");
        new Thread(() =>
        {
            while (true)
            {
                activate.WaitOne();
                Dispatcher.BeginInvoke(new Action(ShowMain));
            }
        })
        {
            IsBackground = true
        }.Start();
        MainWindow = CreateWindow();
        MainWindow.StateChanged += (_, _) =>
        {
            if (MainWindow.WindowState == WindowState.Minimized)
                MainWindow.Hide();
        };
        MainWindow.Closed += (_, _) => Shutdown();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(PsvPrint.Desktop.UiLanguage.Get("T123") + Role, null, (_, _) => Dispatcher.Invoke(ShowMain));
        menu.Items.Add(PsvPrint.Desktop.UiLanguage.Get("T056"), null, (_, _) => Dispatcher.Invoke(ShowWizard));
        var startup = new Forms.ToolStripMenuItem(PsvPrint.Desktop.UiLanguage.Get("T127"))
        {
            CheckOnClick = true,
            Checked = IsStartupEnabled()
        };
        startup.CheckedChanged += (_, _) =>
        {
            try
            {
                SetStartup(startup.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, PsvPrint.Desktop.UiLanguage.Get("T058"));
            }
        };
        menu.Items.Add(startup);
        menu.Opening += (_, _) => startup.Checked = IsStartupEnabled();
        var languageMenu = new Forms.ToolStripMenuItem("Language / ภาษา");
        var thaiMenu = new Forms.ToolStripMenuItem("ไทย");
        var englishMenu = new Forms.ToolStripMenuItem("English");
        void SelectLanguage(string code) { try { UiLanguage.SetLanguage(code); } catch (Exception ex) { MessageBox.Show(ex.Message, "PSV"); } }
        thaiMenu.Click += (_, _) => Dispatcher.Invoke(() => SelectLanguage("th"));
        englishMenu.Click += (_, _) => Dispatcher.Invoke(() => SelectLanguage("en"));
        languageMenu.DropDownItems.Add(thaiMenu); languageMenu.DropDownItems.Add(englishMenu);
        menu.Items.Add(languageMenu);
        menu.Opening += (_, _) =>
        {
            menu.Items[0].Text = UiLanguage.Get("T123") + Role;
            menu.Items[1].Text = UiLanguage.Get("T056");
            startup.Text = UiLanguage.Get("T127");
            menu.Items[menu.Items.Count - 1].Text = UiLanguage.Get("T113");
            thaiMenu.Checked = UiLanguage.Current == "th";
            englishMenu.Checked = UiLanguage.Current == "en";
        };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(PsvPrint.Desktop.UiLanguage.Get("T113"), null, (_, _) => Dispatcher.Invoke(() =>
        {
            ExitRequested = true;
            wizard?.Close();
            MainWindow.Close();
        }));
        tray = new Forms.NotifyIcon
        {
            Text = "PSV Remote Print — " + Role,
            Icon = System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMain);
        tray.BalloonTipClicked += (_, _) => Dispatcher.Invoke(ShowMain);
        // Show once so the existing Loaded handlers start networking and the pipe.
        MainWindow.Show();
        if (!File.Exists(Marker) || Array.Exists(e.Args, argument => argument == "--setup"))
            ShowWizard();
        else
            MainWindow.Hide();
        SessionEnding += (_, _) => ExitRequested = true;
    }

    public void ShowMain()
    {
        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    public void Notify(string title, string message)
    {
        tray?.ShowBalloonTip(6000, title, message, Forms.ToolTipIcon.Info);
    }

    private bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        return key?.GetValue(StartupName) is string;
    }

    private void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled)
            key.SetValue(StartupName, "\"" + Environment.ProcessPath + "\" --tray");
        else
            key.DeleteValue(StartupName, false);
    }

    private void ShowWizard()
    {
        if (wizard is not null)
        {
            wizard.Activate();
            return;
        }

        var panel = new StackPanel
        {
            Margin = new Thickness(26)
        };
        var title = PsvPrint.Desktop.UiLanguage.Bind(new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, Text = PsvPrint.Desktop.UiLanguage.Get("T057") + Role }, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T057") + Role);
        var body = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 16, 0, 18),
            FontSize = 15
        };
        var startup = PsvPrint.Desktop.UiLanguage.Bind(new CheckBox { Content = PsvPrint.Desktop.UiLanguage.Get("T129"), IsChecked = !File.Exists(Marker) || IsStartupEnabled(), Margin = new Thickness(0, 0, 0, 18) }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T129"));
        var action = new Button
        {
            Padding = new Thickness(16, 10, 16, 10),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 12),
            Foreground = Brushes.DarkSlateGray
        };
        var next = PsvPrint.Desktop.UiLanguage.Bind(new Button { Content = PsvPrint.Desktop.UiLanguage.Get("T065"), Padding = new Thickness(16, 10, 16, 10), HorizontalAlignment = HorizontalAlignment.Right }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T065"));
        var back = PsvPrint.Desktop.UiLanguage.Bind(new Button { Content = PsvPrint.Desktop.UiLanguage.Get("T167"), Padding = new Thickness(12, 8, 12, 8), HorizontalAlignment = HorizontalAlignment.Left }, System.Windows.Controls.ContentControl.ContentProperty, () => PsvPrint.Desktop.UiLanguage.Get("T167"));
        var navigation = new DockPanel();
        navigation.Children.Add(back);
        navigation.Children.Add(next);
        panel.Children.Add(new LanguagePicker());
        panel.Children.Add(title);
        panel.Children.Add(body);
        panel.Children.Add(startup);
        panel.Children.Add(action);
        panel.Children.Add(status);
        panel.Children.Add(navigation);
        var steps = CreateSteps();
        int index = 0;
        void Render()
        {
            PsvPrint.Desktop.UiLanguage.Bind(body, System.Windows.Controls.TextBlock.TextProperty, () => PsvPrint.Desktop.UiLanguage.Get("T036", index + 1, steps.Length) + CreateSteps()[index].Description);
            steps = CreateSteps();
            UiLanguage.Bind(action, ContentControl.ContentProperty, () => CreateSteps()[index].ActionLabel);
            status.Text = "";
            back.IsEnabled = index > 0;
            PsvPrint.Desktop.UiLanguage.Bind(next, System.Windows.Controls.ContentControl.ContentProperty, () => index == steps.Length - 1 ? PsvPrint.Desktop.UiLanguage.Get("T158") : PsvPrint.Desktop.UiLanguage.Get("T065"));
        }

        action.Click += async (_, _) =>
        {
            action.IsEnabled = next.IsEnabled = back.IsEnabled = false;
            try
            {
                await steps[index].Run();
                PsvPrint.Desktop.UiLanguage.Bind(status, System.Windows.Controls.TextBlock.TextProperty, () => steps[index].Ready() ? PsvPrint.Desktop.UiLanguage.Get("T081") : CreateSteps()[index].NotReady);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }
            finally
            {
                action.IsEnabled = next.IsEnabled = true;
                back.IsEnabled = index > 0;
            }
        };
        back.Click += (_, _) =>
        {
            if (index > 0)
            {
                index--;
                Render();
            }
        };
        next.Click += (_, _) =>
        {
            try
            {
                if (!steps[index].Ready())
                {
                    UiLanguage.Bind(status, TextBlock.TextProperty, () => CreateSteps()[index].NotReady);
                    return;
                }

                if (index < steps.Length - 1)
                {
                    index++;
                    Render();
                    return;
                }

                SetStartup(startup.IsChecked == true);
                Directory.CreateDirectory(Path.GetDirectoryName(Marker)!);
                File.WriteAllText(Marker, "1");
                wizard!.Close();
                MainWindow.Hide();
                tray!.ShowBalloonTip(3500, "PSV " + Role, PsvPrint.Desktop.UiLanguage.Get("T067"), Forms.ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }
        };
        wizard = new Window
        {
            Title = "PSV Setup — " + Role,
            Width = 620,
            Height = 560,
            Content = panel,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.CanMinimize
        };
        wizard.Closed += (_, _) => wizard = null;
        Render();
        wizard.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        if (ownsMutex)
            mutex?.ReleaseMutex();
        mutex?.Dispose();
        base.OnExit(e);
    }
}

public sealed record WizardStep(string Description, string ActionLabel, Func<System.Threading.Tasks.Task> Run, Func<bool> Ready, string NotReady);


