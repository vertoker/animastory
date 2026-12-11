using System.Text.Json;
using System.Text.RegularExpressions;

namespace AnimaStory.Tests;

public sealed class EditorStringsTests
{
    [Fact]
    public void EmbeddedCatalogsContainValidPlaceholders()
    {
        var assembly = typeof(EditorStrings).Assembly;
        var english = Load("en");
        Assert.Contains("Choose the application language.", english.Keys);
        Assert.Contains("ru", EditorStrings.Languages.Select(locale => locale.Code));
        foreach (var (code, _) in EditorStrings.Languages)
        {
            var catalog = Load(code);
            Assert.Contains("Settings", catalog.Keys);
            Assert.Contains("Choose the application language.", catalog.Keys);
            foreach (var (text, translation) in catalog)
            {
                Assert.True(english.ContainsKey(text), $"Unknown {code} key: {text}");
                Assert.False(string.IsNullOrWhiteSpace(translation), $"Empty {code} translation: {text}");
                Assert.Equal(Placeholders(english[text]), Placeholders(translation));
            }
        }

        Dictionary<string, string> Load(string code)
        {
            using var stream = assembly.GetManifestResourceStream($"Animastory.Strings.{code}.json");
            Assert.NotNull(stream);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        }
    }

    private static string[] Placeholders(string value) =>
        Regex.Matches(value, @"\{\d+(?::[^}]+)?\}").Select(match => match.Value).Order().ToArray();
}
