// Checks NYarPit\Languages\*.json against the code: texts that no longer exist, other places for names and numbers, texts that one language lacks, letters our font lacks.
// From the repo root: dotnet run --project tools/CheckTexts -- NYarPit
using Microsoft.CodeAnalysis.CSharp; using Microsoft.CodeAnalysis.CSharp.Syntax; using System.Text.Json; using System.Text.RegularExpressions;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var root = args[0];
CSharpSyntaxTree Read(string f) => (CSharpSyntaxTree)CSharpSyntaxTree.ParseText(File.ReadAllText(f), new CSharpParseOptions(LanguageVersion.Preview));
string Key(InterpolatedStringExpressionSyntax i) { var k = 0; return string.Concat(i.Contents.Select(c => c is InterpolatedStringTextSyntax t ? t.TextToken.ValueText : "{" + k++ + (c as InterpolationSyntax)?.FormatClause + "}")); }
var code = new HashSet<string>();
foreach (var f in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(Path.GetRelativePath(root, f), @"^(bin|obj)[\\/]")))
    foreach (var n in Read(f).GetRoot().DescendantNodes())
    {
        if (n is LiteralExpressionSyntax { Token.Value: string s }) { code.Add(s); code.Add(Regex.Replace(s, "##.*", "")); foreach (var part in s.Split('\0')) code.Add(part); }
        if (n is InterpolatedStringExpressionSyntax i) code.Add(Key(i));
    }
var all = new[] { "German", "French", "Japanese" }.ToDictionary(l => l, l => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText($"{root}/Languages/{l}.json")));
string P(string t) => string.Join(",", Regex.Matches(t, @"\{\d+").Select(m => m.Value).Distinct().Order());
foreach (var (l, t) in all)
{
    Console.WriteLine($"{l}: {t.Count}");
    foreach (var (k, v) in t) { if (!code.Contains(k)) Console.WriteLine("  not in code: " + k); if (P(k) != P(v)) Console.WriteLine("  places: " + k); }
    foreach (var k in all.Values.SelectMany(x => x.Keys).Distinct().Where(k => !t.ContainsKey(k))) Console.WriteLine("  missing: " + k);
    if (l != "Japanese") foreach (var c in t.Values.SelectMany(v => v).Where(c => c != '\n' && !(c >= 0x20 && c <= 0x24F || c >= 0x2010 && c <= 0x2044)).Distinct()) Console.WriteLine($"  letter not in font: {c}");
}
