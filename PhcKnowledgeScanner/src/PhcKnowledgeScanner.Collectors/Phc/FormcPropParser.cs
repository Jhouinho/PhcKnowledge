using System.Text.RegularExpressions;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>Parse formc.prop — DOC-12 grelhas ocultas (udcVisible + Xexpressao) e resumo de desenho.</summary>
public static partial class FormcPropParser
{
    [GeneratedRegex(
        @"udcVisible\s*=\s*(?<v>\.F\.|\.T\.|\.f\.|\.t\.|0|1)(?!\w)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UdcVisibleRegex();

    [GeneratedRegex(
        @"Xexpressao\s*(?<code>.*?)\s*Xexpressao",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex XexpressaoRegex();

    [GeneratedRegex(
        @"^(?<k>Name|Caption|Class|BaseClass|ControlSource|Left|Top|Width|Height|Enabled|ReadOnly|Visible|ToolTipText)\s*=\s*(?<v>.*)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PropLineRegex();

    public static FormcPropParseResult Parse(string? prop)
    {
        if (string.IsNullOrEmpty(prop))
        {
            return FormcPropParseResult.Empty;
        }

        return new FormcPropParseResult(TryParseUdcVisible(prop), TryExtractXexpressao(prop));
    }

    /// <summary>Extrai propriedades de desenho relevantes para o resumo da personalização.</summary>
    public static IReadOnlyDictionary<string, string> ExtractDesignProps(string? prop)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(prop))
        {
            return result;
        }

        foreach (Match match in PropLineRegex().Matches(prop))
        {
            var key = match.Groups["k"].Value.Trim();
            var val = StripQuotes(match.Groups["v"].Value.Trim());
            if (string.IsNullOrWhiteSpace(val))
            {
                continue;
            }

            // primeira ocorrência ganha (props VFP costumam ser únicas)
            if (!result.ContainsKey(key))
            {
                result[key] = val;
            }
        }

        return result;
    }

    private static string StripQuotes(string value)
    {
        if (value.Length >= 2
            && ((value[0] == '"' && value[^1] == '"')
                || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    public static bool? TryParseUdcVisible(string prop)
    {
        var match = UdcVisibleRegex().Match(prop);
        if (!match.Success)
        {
            return null;
        }

        var v = match.Groups["v"].Value;
        if (v.Equals(".F.", StringComparison.OrdinalIgnoreCase) || v.Equals("0", StringComparison.Ordinal))
        {
            return false;
        }

        if (v.Equals(".T.", StringComparison.OrdinalIgnoreCase) || v.Equals("1", StringComparison.Ordinal))
        {
            return true;
        }

        return null;
    }

    public static string? TryExtractXexpressao(string prop)
    {
        var match = XexpressaoRegex().Match(prop);
        if (!match.Success)
        {
            return null;
        }

        var code = match.Groups["code"].Value;
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        code = StripLargePropNoise(code.Trim());
        if (code.Length >= 2 && code[0] == '"' && code[^1] == '"')
        {
            code = code[1..^1];
        }

        return string.IsNullOrWhiteSpace(code) ? null : code;
    }

    private static string StripLargePropNoise(string code) =>
        code.Replace("<«LARGEPROP_INI»>", "", StringComparison.OrdinalIgnoreCase)
            .Replace("<«LARGEPROP_FIM»>", "", StringComparison.OrdinalIgnoreCase)
            .Replace("<LARGEPROP_INI>", "", StringComparison.OrdinalIgnoreCase)
            .Replace("<LARGEPROP_FIM>", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
}

public readonly record struct FormcPropParseResult(bool? UdcVisible, string? Xexpressao)
{
    public static FormcPropParseResult Empty { get; } = new(null, null);

    public bool IsHiddenWithCode => UdcVisible == false && !string.IsNullOrWhiteSpace(Xexpressao);
}
