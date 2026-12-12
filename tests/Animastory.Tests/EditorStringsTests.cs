using System.Text.Json;
using System.Text.RegularExpressions;

namespace Animastory.Tests;

public sealed class EditorStringsTests
{
    [Fact]
    public void EmbeddedCatalogsContainValidPlaceholders()
    {
        var assembly = typeof(EditorStrings).Assembly;
        var english = Load("en");
        Assert.Contains("Choose the application language.", english.Keys);
        Assert.Equal(18, EditorStrings.Languages.Count);
        foreach (var (code, _) in EditorStrings.Languages)
        {
            var catalog = Load(code);
            Assert.Equal(english.Keys.Order(), catalog.Keys.Order());
            foreach (var (text, translation) in catalog)
            {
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
