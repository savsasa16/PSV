using PsvPrint.Desktop;
using System.Windows;
namespace PsvPrint.Host;
public partial class App : DesktopApp
{
    [System.STAThread] public static void Main() => new App().Run();
    protected override string Role => "Host";
    protected override Window CreateWindow() => new MainWindow();
    protected override WizardStep[] CreateSteps() => ((MainWindow)MainWindow).SetupSteps();
}

