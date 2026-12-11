using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;
using System.Xml.Linq;
var paths = new[]{"src/PsvPrint.Client/MainWindow.xaml.cs","src/PsvPrint.Host/MainWindow.xaml.cs","src/Desktop/DesktopApp.cs","src/PsvPrint.Setup/SetupApp.cs","src/PsvPrint.Setup/InstallerFiles.cs","src/PsvPrint.Client/PairingClient.cs"};
var strings=new SortedSet<string>(StringComparer.Ordinal);
foreach(var path in paths) {
var root=CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
foreach(var node in root.DescendantNodes()) {
if(node is InterpolatedStringExpressionSyntax inter && HasThai(inter.ToString())) strings.Add(Format(inter).Text);
else if(node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression) && HasThai(lit.Token.ValueText)) strings.Add(lit.Token.ValueText);
}}
foreach(var path in new[]{"src/PsvPrint.Client/MainWindow.xaml","src/PsvPrint.Host/MainWindow.xaml"}) foreach(var a in XDocument.Load(path).Descendants().Attributes()) if(HasThai(a.Value)) strings.Add(a.Value);
if(args.Length==0 || args[0]=="collect") {
var catalog=strings.Select((s,i)=>new Entry("T"+(i+1).ToString("000"),s,"")).ToArray();
File.WriteAllText("src/Desktop/Strings.json",JsonSerializer.Serialize(catalog,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
foreach(var item in catalog) Console.WriteLine(item.Key+" "+JsonSerializer.Serialize(item.Thai,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
} else {
var entries=JsonSerializer.Deserialize<Entry[]>(File.ReadAllText("src/Desktop/Strings.json"))!;
var map=entries.ToDictionary(e=>e.Thai,e=>e.Key);
foreach(var path in paths){var root=CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();File.WriteAllText(path,new Rewriter(map).Visit(root)!.NormalizeWhitespace().ToFullString()+Environment.NewLine);}
foreach(var path in new[]{"src/PsvPrint.Client/MainWindow.xaml","src/PsvPrint.Host/MainWindow.xaml"}) {
var doc=XDocument.Load(path);doc.Root!.SetAttributeValue(XNamespace.Xmlns+"loc","clr-namespace:PsvPrint.Desktop");
foreach(var a in doc.Descendants().Attributes().Where(a=>HasThai(a.Value)).ToArray())a.Value="{loc:Text "+map[a.Value]+"}";
doc.Save(path);
}
}
static bool HasThai(string s)=>s.Any(c=>c>='\u0e00'&&c<='\u0e7f');
static (string Text,List<ExpressionSyntax> Values) Format(InterpolatedStringExpressionSyntax inter) {
var text="";var values=new List<ExpressionSyntax>();
foreach(var content in inter.Contents) {
if(content is InterpolatedStringTextSyntax t)text+=t.TextToken.ValueText;
else if(content is InterpolationSyntax i){text+="{"+values.Count+(i.AlignmentClause is null?"":","+i.AlignmentClause.Value)+(i.FormatClause is null?"":":"+i.FormatClause.FormatStringToken.ValueText)+"}";values.Add(i.Expression);}}
return(text,values);
}
record Entry(string Key,string Thai,string English);
class Rewriter(Dictionary<string,string> map):CSharpSyntaxRewriter {
static bool Thai(string s)=>s.Any(c=>c>='\u0e00'&&c<='\u0e7f');
ExpressionSyntax Get(string key,IEnumerable<ExpressionSyntax>? values=null)=>SyntaxFactory.InvocationExpression(SyntaxFactory.ParseExpression("PsvPrint.Desktop.UiLanguage.Get"),SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(new[]{SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,SyntaxFactory.Literal(map[key])))}.Concat((values??Array.Empty<ExpressionSyntax>()).Select(SyntaxFactory.Argument)))));
public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)=>node.IsKind(SyntaxKind.StringLiteralExpression)&&Thai(node.Token.ValueText)?Get(node.Token.ValueText).WithTriviaFrom(node):base.VisitLiteralExpression(node);
public override SyntaxNode? VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node) {
if(!Thai(node.ToString())) return base.VisitInterpolatedStringExpression(node);
var text="";var values=new List<ExpressionSyntax>();foreach(var c in node.Contents){if(c is InterpolatedStringTextSyntax t)text+=t.TextToken.ValueText;else if(c is InterpolationSyntax i){text+="{"+values.Count+(i.AlignmentClause is null?"":","+i.AlignmentClause.Value)+(i.FormatClause is null?"":":"+i.FormatClause.FormatStringToken.ValueText)+"}";values.Add((ExpressionSyntax)Visit(i.Expression)!);}}
return Get(text,values).WithTriviaFrom(node);
}
public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node) {
if(node.Expression is AssignmentExpressionSyntax a && a.Left is MemberAccessExpressionSyntax m && Thai(a.Right.ToString()) && Property(m.Name.Identifier.Text) is string prop){var right=Visit(a.Right)!;return SyntaxFactory.ParseStatement($"PsvPrint.Desktop.UiLanguage.Bind({m.Expression}, {prop}, () => {right});").WithTriviaFrom(node);}
return base.VisitExpressionStatement(node);
}
public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node) {
var result=(ExpressionSyntax)base.VisitObjectCreationExpression(node)!;
if(node.Initializer is not null)foreach(var a in node.Initializer.Expressions.OfType<AssignmentExpressionSyntax>())if(a.Left is IdentifierNameSyntax name && Thai(a.Right.ToString()) && Property(name.Identifier.Text) is string prop && !node.Type.ToString().Contains("Forms") && !node.Type.ToString().Contains("Dialog")) result=SyntaxFactory.ParseExpression($"PsvPrint.Desktop.UiLanguage.Bind({result}, {prop}, () => {Visit(a.Right)})");
return result.WithTriviaFrom(node);
}
static string? Property(string name)=>name switch {"Text"=>"System.Windows.Controls.TextBlock.TextProperty","Content"=>"System.Windows.Controls.ContentControl.ContentProperty","Header"=>"System.Windows.Controls.HeaderedContentControl.HeaderProperty","Title"=>"System.Windows.Window.TitleProperty",_=>null};
}

