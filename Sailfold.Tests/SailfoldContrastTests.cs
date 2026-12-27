using System.Globalization;
using System.Text.Json;

namespace Sailfold.Tests;

/// <summary>Checks the Sailfold color tokens in <c>docs/brand/sailfold/tokens.json</c> against WCAG 2.2 AA.</summary>
public sealed class SailfoldContrastTests
{
    private const double Text = 4.5;
    private const double NonText = 3.0;

    /// <summary>Every foreground and background pair the style guide allows.</summary>
    private static readonly (string Foreground, string Background, double Minimum)[] Pairs =
    [
        ("ink", "canvas", Text), ("ink", "surface", Text), ("ink", "sunk", Text), ("ink", "accentSoft", Text),
        ("muted", "canvas", Text), ("muted", "surface", Text), ("muted", "sunk", Text),
        ("accent", "canvas", Text), ("accent", "surface", Text), ("accent", "accentSoft", Text),
        ("onAccent", "accent", Text),
        ("attention", "canvas", Text), ("attention", "surface", Text), ("attention", "attentionSoft", Text),
        ("success", "canvas", Text), ("success", "surface", Text), ("success", "successSoft", Text),
        ("danger", "canvas", Text), ("danger", "surface", Text), ("danger", "dangerSoft", Text),
        ("info", "canvas", Text), ("info", "surface", Text), ("info", "infoSoft", Text),
        ("onFeature", "feature", Text), ("onFeatureMuted", "feature", Text), ("feature", "onFeature", Text),
        ("control", "canvas", NonText), ("control", "surface", NonText),
    ];

    /// <summary>Each allowed pair meets its minimum contrast ratio in both themes.</summary>
    /// <param name="theme">The theme in the token file: <c>light</c> or <c>dark</c>.</param>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Every_color_pair_meets_its_contrast_ratio(string theme)
    {
        using var tokens = JsonDocument.Parse(File.ReadAllText(TokenFile()));
        var colors = tokens.RootElement.GetProperty(theme);

        var failures = Pairs
            .Select(p => (p.Foreground, p.Background, p.Minimum, Ratio: Contrast(
                colors.GetProperty(p.Foreground).GetString()!, colors.GetProperty(p.Background).GetString()!)))
            .Where(p => p.Ratio < p.Minimum)
            .Select(p => string.Create(CultureInfo.InvariantCulture,
                $"{theme}: {p.Foreground} on {p.Background} is {p.Ratio:F2}:1, needs {p.Minimum}:1. Change one of them in docs/brand/sailfold/tokens.json."))
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static double Contrast(string first, string second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int start)
        {
            var value = int.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }

    private static string TokenFile()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "docs", "brand", "sailfold", "tokens.json");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException(
            $"docs/brand/sailfold/tokens.json was not found above {AppContext.BaseDirectory}. Run the tests from a repository checkout.");
    }
}
