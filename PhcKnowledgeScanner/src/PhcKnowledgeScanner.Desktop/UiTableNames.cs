namespace PhcKnowledgeScanner.Desktop;

/// <summary>Formatação de nomes de tabela na UI — omite schema <c>dbo</c>.</summary>
internal static class UiTableNames
{
    public static string Format(string? schema, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.IsNullOrWhiteSpace(schema) ? "(n/d)" : schema.Trim();
        }

        var table = name.Trim();
        if (string.IsNullOrWhiteSpace(schema)
            || schema.Equals("dbo", StringComparison.OrdinalIgnoreCase))
        {
            return table;
        }

        return $"{schema.Trim()}.{table}";
    }

    /// <summary>Remove prefixo <c>dbo.</c> / <c>table:dbo.</c> de um identificador já formatado.</summary>
    public static string StripDefaultSchema(string? qualified)
    {
        if (string.IsNullOrWhiteSpace(qualified))
        {
            return "(n/d)";
        }

        var s = qualified.Trim();
        if (s.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
        {
            s = s["table:".Length..];
        }

        if (s.StartsWith("dbo.", StringComparison.OrdinalIgnoreCase))
        {
            return s[4..];
        }

        return s;
    }
}
