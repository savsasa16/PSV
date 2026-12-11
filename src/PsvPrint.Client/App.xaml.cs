using PsvPrint.Desktop;
using System.Windows;
namespace PsvPrint.Client;
public partial class App : DesktopApp
{
    [System.STAThread] public static void Main() => new App().Run();
    protected override string Role => "Client";
    protected override Window CreateWindow() => new MainWindow();
    protected override WizardStep[] CreateSteps() => ((MainWindow)MainWindow).SetupSteps();
}

