using System.Text.RegularExpressions;
using Prisma.Core.Localization;
using Xunit;

namespace Prisma.Core.Tests;

// L es estado global: estos tests no corren en paralelo con los demás y dejan el español al terminar.
[CollectionDefinition("L", DisableParallelization = true)]
public class LocalizationCollection;

[Collection("L")]
public class LocalizationTests
{
    [Theory]
    [InlineData("", "es-AR", "es")]
    [InlineData("", "es-ES", "es")]
    [InlineData("", "en-US", "en")]
    [InlineData("", "pt-BR", "pt-BR")]
    [InlineData("", "pt-PT", "pt-BR")]
    [InlineData("", "de-AT", "de")]
    [InlineData("", "fr-CA", "fr")]
    [InlineData("", "ja-JP", "ja")]
    [InlineData("", "zh-CN", "zh-Hans")]
    [InlineData("", "ru-RU", "ru")]
    [InlineData("", "ko-KR", "en")]
    [InlineData("it", "en-US", "it")]
    [InlineData("xx", "fr-FR", "fr")]
    public void Resolves(string setting, string culture, string expected) =>
        Assert.Equal(expected, L.Resolve(setting, culture));

    [Fact]
    public void FallsBackToSpanish()
    {
        try
        {
            L.Load("en", new Dictionary<string, string> { ["Brillo"] = "Brightness", ["Nivel {0}"] = "Level {1}" });
            Assert.Equal("Brightness", L.T("Brillo"));
            Assert.Equal("Audio", L.T("Audio"));
            // Una traducción con un formato roto no rompe la app: se usa el español.
            Assert.Equal("Nivel 3", L.F("Nivel {0}", 3));
        }
        finally { L.Load(L.Base); }
    }

    [Fact]
    public void EveryLanguageIsEmbedded()
    {
        foreach (var lang in L.Languages.Where(l => l.Code != L.Base))
        {
            try
            {
                L.Load(lang.Code);
                Assert.NotEqual("Brillo", L.T("Brillo"));
            }
            finally { L.Load(L.Base); }
        }
    }

    private static readonly Regex Placeholder = new(@"\{\d+(:[^}]*)?\}");

    /// <summary>
    /// Cada texto que la app traduce (XAML <c>{l:T '…'}</c> y C# <c>L.T</c>/<c>L.F</c>) tiene que estar en todos
    /// los idiomas, con los mismos <c>{0}</c>, <c>{1}</c>…: así un texto nuevo sin traducir rompe la CI.
    /// </summary>
    [Fact]
    public void EveryTextIsTranslated()
    {
        var keys = SourceKeys();
        Assert.NotEmpty(keys);
        foreach (var lang in L.Languages.Where(l => l.Code != L.Base))
        {
            using var stream = typeof(L).Assembly.GetManifestResourceStream($"Prisma.Core.Localization.{lang.Code}.json")!;
            var catalog = L.Parse(stream);
            var missing = keys.Where(k => !catalog.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0, $"Faltan en {lang.Code}.json:\n" + string.Join("\n", missing));
            var unused = catalog.Keys.Where(k => !keys.Contains(k)).ToList();
            Assert.True(unused.Count == 0, $"Sobran en {lang.Code}.json:\n" + string.Join("\n", unused));
            foreach (var (k, v) in catalog)
            {
                var a = Placeholder.Matches(k).Select(m => m.Value).Order();
                var b = Placeholder.Matches(v).Select(m => m.Value).Order();
                Assert.True(a.SequenceEqual(b), $"{lang.Code}: «{v}» no tiene los mismos marcadores que «{k}»");
            }
        }
    }

    private static HashSet<string> SourceKeys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Prisma.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var src = Path.Combine(dir.FullName, "src");
        var keys = new HashSet<string>();
        bool InBuild(string f) => f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                                  f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}");
        foreach (var f in Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories).Where(f => !InBuild(f)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"\{l:T '((?:[^'\\]|\\.)*)'\}"))
                keys.Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Replace("\\'", "'").Replace("\\\\", "\\")));
        foreach (var f in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !InBuild(f)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"L\.[TF]\(""((?:[^""\\]|\\.)*)"""))
                keys.Add(Regex.Unescape(m.Groups[1].Value));
        return keys;
    }
}
