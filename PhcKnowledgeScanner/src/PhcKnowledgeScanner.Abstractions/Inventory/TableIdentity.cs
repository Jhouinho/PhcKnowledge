namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Identidade técnica de tabelas: <c>schema.table</c>.
/// Tabelas PHC standard resolvem-se preferencialmente em <c>dbo</c>.
/// </summary>
public static class TableIdentity
{
    public const string DefaultSchema = "dbo";

    public static string Qualify(string? schema, string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var s = string.IsNullOrWhiteSpace(schema) ? DefaultSchema : schema.Trim();
        return $"{s}.{table.Trim()}";
    }

    public static string Display(string? schema, string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var s = string.IsNullOrWhiteSpace(schema) ? DefaultSchema : schema.Trim();
        return s.Equals(DefaultSchema, StringComparison.OrdinalIgnoreCase)
            ? table.Trim()
            : $"{s}.{table.Trim()}";
    }

    public static bool TryParseQualified(string? qualified, out string schema, out string table)
    {
        schema = DefaultSchema;
        table = "";
        if (string.IsNullOrWhiteSpace(qualified))
        {
            return false;
        }

        var value = qualified.Trim();
        if (value.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
        {
            value = value["table:".Length..];
        }

        var dot = value.IndexOf('.');
        if (dot <= 0 || dot >= value.Length - 1)
        {
            table = value;
            return !string.IsNullOrWhiteSpace(table);
        }

        schema = value[..dot];
        table = value[(dot + 1)..];
        return !string.IsNullOrWhiteSpace(schema) && !string.IsNullOrWhiteSpace(table);
    }

    public static bool TryFromRecord(TechnicalObjectRecord record, out string schema, out string table)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (TryParseQualified(record.ObjectId, out schema, out table))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(record.Name))
        {
            schema = string.IsNullOrWhiteSpace(record.SchemaName) ? DefaultSchema : record.SchemaName.Trim();
            // SchemaName em phc.user_field é "schema.table" — não usar como schema puro.
            if (schema.Contains('.', StringComparison.Ordinal))
            {
                schema = DefaultSchema;
            }

            table = record.Name.Trim();
            return true;
        }

        schema = DefaultSchema;
        table = "";
        return false;
    }

    /// <summary>
    /// Resolve um marcador PHC (nome curto) preferindo <c>dbo.name</c>;
    /// se não existir dbo, usa a única ocorrência noutro esquema.
    /// </summary>
    public static bool TryResolveShortName<T>(
        IReadOnlyDictionary<string, T> byQualifiedKey,
        string shortName,
        out T value)
    {
        ArgumentNullException.ThrowIfNull(byQualifiedKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(shortName);

        var dboKey = Qualify(DefaultSchema, shortName);
        if (byQualifiedKey.TryGetValue(dboKey, out value!))
        {
            return true;
        }

        T? found = default;
        var matches = 0;
        foreach (var (key, candidate) in byQualifiedKey)
        {
            if (!TryParseQualified(key, out _, out var table))
            {
                continue;
            }

            if (!table.Equals(shortName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            found = candidate;
            matches++;
            if (matches > 1)
            {
                value = default!;
                return false;
            }
        }

        if (matches == 1)
        {
            value = found!;
            return true;
        }

        value = default!;
        return false;
    }
}
