using System.Text.RegularExpressions;

namespace CommunicationTool.App.Protocols.Parsers;

public static class WeightParser
{
    private static readonly Regex WeightRegex = new(
        @"WEIGHT\s*:\s*([+-]?\d+(?:\.\d+)?)\s*(kg|g)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParse(string frameText, out string weight)
    {
        var match = WeightRegex.Match(frameText);
        if (!match.Success)
        {
            weight = string.Empty;
            return false;
        }
        string numeric = match.Groups[1].Value;
        string unit = string.IsNullOrWhiteSpace(match.Groups[2].Value) ? "kg" : match.Groups[2].Value;
        weight = $"{numeric} {unit}";
        return true;
    }
}
