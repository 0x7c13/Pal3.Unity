// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string fonts = "Assets/Resources/Fonts/";
var charset = File.ReadAllText(fonts + "charset.txt").EnumerateRunes().ToHashSet();
// Stop before Unity's serialized texture. Only pre-baked entries count.
var atlas = File.ReadLines(fonts + "LXGWWenKai-Regular SDF.asset")
    .Select(line => line.TrimStart())
    .SkipWhile(line => line != "m_CharacterTable:")
    .TakeWhile(line => line != "m_AtlasTextures:")
    .Where(line => line.StartsWith("m_Unicode: "))
    .Select(line => new Rune(int.Parse(line["m_Unicode: ".Length..])))
    .ToHashSet();

var missing = new HashSet<Rune>();
void Check(string text, string source, SyntaxToken token = default)
{
    foreach (var c in text.EnumerateRunes())
    {
        if (Rune.IsControl(c) || c.Value is 0xFEFF or 0x2028 or 0x2029)
            continue;
        if ((charset.Contains(c) && atlas.Contains(c)) || !missing.Add(c))
            continue;
        string target = !charset.Contains(c) ? "charset.txt" : "LXGWWenKai-Regular SDF";
        string location = token.SyntaxTree == null ? source :
            $"{source}:{token.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
        Console.Error.WriteLine($"{location} contains '{c}' (U+{c.Value:X4}) missing from {target}");
    }
}

foreach (string list in Directory.EnumerateFiles(fonts, "charset*.txt"))
    Check(File.ReadAllText(list), list);

string[] platforms = ["UNITY_IOS UNITY_IPHONE ENABLE_IL2CPP", "UNITY_ANDROID ENABLE_IL2CPP",
    "UNITY_ANDROID ENABLE_MONO", "UNITY_STANDALONE UNITY_STANDALONE_WIN",
    "UNITY_STANDALONE UNITY_STANDALONE_OSX", "UNITY_STANDALONE UNITY_STANDALONE_LINUX"];
var configurations = new List<CSharpParseOptions>();
var files = Directory.EnumerateFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories)
    .Where(path => !path.Split(Path.DirectorySeparatorChar).Contains("Editor")).ToArray();
foreach (string game in new[] { "PAL3", "PAL3A" })
{
    string index = $"Mods/{game}/index.json";
    using var packages = JsonDocument.Parse(File.ReadAllText(index));
    foreach (var package in packages.RootElement.EnumerateObject())
    {
        foreach (string field in new[] { "title", "description" })
        {
            if (package.Value.TryGetProperty(field, out var value))
                Check(value.GetString(), index + "/" + package.Name);
        }
    }

    foreach (string platform in platforms)
        configurations.Add(new CSharpParseOptions(preprocessorSymbols: (game + " UNITY_2022_1_OR_NEWER " + platform).Split(' ')));
}

foreach (string file in files)
{
    string code = File.ReadAllText(file);
    foreach (var options in configurations)
    {
        var root = CSharpSyntaxTree.ParseText(code, options).GetRoot();
        foreach (var token in root.DescendantTokens())
        {
            if (token.Kind() is SyntaxKind.CharacterLiteralToken or SyntaxKind.StringLiteralToken
                or SyntaxKind.InterpolatedStringTextToken or SyntaxKind.MultiLineRawStringLiteralToken
                or SyntaxKind.SingleLineRawStringLiteralToken)
                Check(token.ValueText, file, token);
        }
        if (!root.ContainsDirectives)
            break;
    }
}

foreach (var file in Directory.EnumerateFiles("Assets/Resources/UI", "*.uxml", SearchOption.AllDirectories))
{
    foreach (var value in XDocument.Load(file).Descendants().Attributes("text"))
        Check(value.Value, file);
}

Console.WriteLine($"Bundled font: {atlas.Count} atlas entries, {missing.Count} missing characters.");
return missing.Count == 0 ? 0 : 1;
