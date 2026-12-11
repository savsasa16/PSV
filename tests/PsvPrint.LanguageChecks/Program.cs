using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using PsvPrint.Desktop;
internal static class Program {
static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
[STAThread] static void Main(){
var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};DesktopTheme.Apply(app);
using var catalog=typeof(UiLanguage).Assembly.GetManifestResourceStream("PsvPrint.Strings.json")!;
using var entries=JsonDocument.Parse(catalog);
foreach(var entry in entries.RootElement.EnumerateArray()){
var key=entry.GetProperty("Key").GetString()!;var th=entry.GetProperty("Thai").GetString()!;var en=entry.GetProperty("English").GetString()!;
Check(!string.IsNullOrWhiteSpace(en),"English translation "+key);
var a=Regex.Matches(th,@"\{(\d+)(?:[:,}])").Select(m=>m.Groups[1].Value).Order().ToArray();var b=Regex.Matches(en,@"\{(\d+)(?:[:,}])").Select(m=>m.Groups[1].Value).Order().ToArray();
if(!a.SequenceEqual(b))throw new Exception("Format placeholders differ: "+key);
var values=Enumerable.Repeat<object>("TEST",a.Length==0?0:a.Select(int.Parse).Max()+1).ToArray();
UiLanguage.SetLanguage("en",false);var translated=UiLanguage.Get(key,values);if(Regex.IsMatch(translated,@"[\u0E00-\u0E7F]"))throw new Exception("Thai remains in English "+key);
UiLanguage.SetLanguage("th",false);UiLanguage.Get(key,values);
}
Console.WriteLine("PASS: Every catalog entry has valid matching format placeholders");
foreach(var role in new[]{"Host","Client"}) {
var xaml=File.ReadAllText($"src/PsvPrint.{role}/MainWindow.xaml");
xaml=Regex.Replace(xaml," x:Class=\"[^\"]+\"","");xaml=Regex.Replace(xaml," (Click|SelectionChanged)=\"[^\"]+\"","");xaml=xaml.Replace("clr-namespace:PsvPrint.Desktop\"","clr-namespace:PsvPrint.Desktop;assembly=PsvPrint.Client\"");
var window=(Window)XamlReader.Parse(xaml);window.Show();window.UpdateLayout();
var label=role=="Client"?(TextBlock)window.FindName("QueueDestinationText"):(TextBlock)window.FindName("PendingCountText");
Check(Regex.IsMatch(label.Text,@"[\u0E00-\u0E7F]"),role+" starts with Thai");
UiLanguage.SetLanguage("en",false);window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
Check(!Regex.IsMatch(label.Text,@"[\u0E00-\u0E7F]"),role+" switches static labels to English");
var status=new TextBlock();UiLanguage.Bind(status,TextBlock.TextProperty,()=>UiLanguage.Get("T106","HOST-A"));
Check(status.Text.Contains("HOST-A")&&status.Text.Contains("Request sent"),"Dynamic English message preserves Host name");
UiLanguage.SetLanguage("th",false);window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
Check(Regex.IsMatch(status.Text,@"[\u0E00-\u0E7F]")&&status.Text.Contains("HOST-A"),"Dynamic status switches back to Thai");
window.Close();
}
Console.WriteLine("All language checks passed; saved user preferences were not changed.");
}
}
