using System.Text.Json;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

public static class DatabaseHealthAnalytics
{
    public static DatabaseHealthReport Build(
        IEnumerable<TechnicalObjectRecord> objects,
        int topN = 20)
    {
        ArgumentNullException.ThrowIfNull(objects);

        var tables = objects
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .Select(ParseTable)
            .Where(t => t is not null)
            .Select(t => t!)
            .ToList();

        // Complemento: se o summary da tabela não tiver userFieldCount, contar a partir de phc.user_field.
        var userFieldsByTable = objects
            .Where(o => string.Equals(o.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase))
            .GroupBy(o => NormalizeParent(o.ParentObjectId, o.SchemaName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var t in tables)
        {
            if (t.UserFieldCount <= 0
                && userFieldsByTable.TryGetValue($"{t.Schema}.{t.Table}", out var uf))
            {
                t.UserFieldCount = uf;
            }
        }

        var top = tables
            .Where(t => t.ColumnCount > 0)
            .OrderByDescending(t => t.ColumnCount)
            .ThenByDescending(t => t.UserFieldCount)
            .ThenBy(t => t.Table, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, topN))
            .Select(t =>
            {
                var alert = DatabaseJunkHeuristics.AlertForColumnCount(t.ColumnCount);
                var pct = t.ColumnCount * 100.0 / SqlServerTableLimits.MaxColumns;
                return new TableColumnLoadItem(
                    t.ObjectId,
                    t.Schema,
                    t.Table,
                    t.ColumnCount,
                    t.UserFieldCount,
                    t.RowCount,
                    t.SizeKb,
                    alert,
                    pct);
            })
            .ToList();

        var junk = new List<DatabaseJunkItem>();
        var officialHits = 0;
        var customCount = 0;
        var unknownCount = 0;
        var dicAvailable = tables.Any(t => t.InInstallationDictionary.HasValue);

        foreach (var t in tables)
        {
            var isOfficial = PhcOfficialTableCatalog.IsOfficial(t.Table);
            var isCustom = TableInventoryClassification.IsCandidateCustomName(t.Table);
            var isMs = string.Equals(t.Classification, TableInventoryClassification.SqlSystem, StringComparison.OrdinalIgnoreCase)
                       || t.IsMsShipped;

            if (isOfficial)
            {
                officialHits++;
            }
            else if (isCustom)
            {
                customCount++;
            }
            else if (!isMs)
            {
                unknownCount++;
            }

            var reason = DatabaseJunkHeuristics.DescribeJunkReason(
                t.Table,
                isOfficial,
                isCustom,
                isMs,
                t.InInstallationDictionary);
            if (reason is null)
            {
                continue;
            }

            junk.Add(new DatabaseJunkItem(
                t.ObjectId,
                t.Schema,
                t.Table,
                reason,
                t.Classification ?? TableInventoryClassification.ApplicationOrUnknown,
                t.RowCount,
                t.SizeKb,
                t.ColumnCount > 0 ? t.ColumnCount : null));
        }

        junk = junk
            // BACKUP% e fora do dic primeiro, depois por tamanho.
            .OrderByDescending(j => DatabaseJunkHeuristics.IsBackupPrefixTable(j.Table))
            .ThenByDescending(j => j.Reason.Contains("dbo.dic", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(j => j.SizeKb ?? 0)
            .ThenBy(j => j.Table, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var backupCount = junk.Count(j => DatabaseJunkHeuristics.IsBackupPrefixTable(j.Table));
        var backupSizeKb = junk
            .Where(j => DatabaseJunkHeuristics.IsBackupPrefixTable(j.Table))
            .Sum(j => j.SizeKb ?? 0);
        // Fora do dbo.dic, excluindo pacotes ISV conhecidos (Syslog KApps, etc.).
        var missingDic = tables
            .Where(t => t.InInstallationDictionary == false
                        && !t.IsMsShipped
                        && !PhcKnownAddonCatalog.IsKnownAddon(t.Table))
            .ToList();

        return new DatabaseHealthReport(
            top,
            junk,
            junk.Sum(j => j.SizeKb ?? 0),
            officialHits,
            customCount,
            unknownCount,
            backupCount,
            backupSizeKb,
            dicAvailable,
            missingDic.Count,
            missingDic.Sum(t => t.SizeKb ?? 0));
    }

    private static string NormalizeParent(string? parentObjectId, string? schemaFallback)
    {
        if (!string.IsNullOrWhiteSpace(parentObjectId)
            && parentObjectId.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
        {
            return parentObjectId["table:".Length..];
        }

        // ParentType em user_field é "schema.table"
        if (!string.IsNullOrWhiteSpace(schemaFallback) && schemaFallback.Contains('.', StringComparison.Ordinal))
        {
            return schemaFallback;
        }

        return schemaFallback ?? string.Empty;
    }

    private static MutableTable? ParseTable(TechnicalObjectRecord record)
    {
        var schema = record.SchemaName ?? "dbo";
        var table = record.Name;
        if (string.IsNullOrWhiteSpace(table))
        {
            return null;
        }

        // objectId table:schema.name
        if (!string.IsNullOrWhiteSpace(record.ObjectId)
            && record.ObjectId.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = record.ObjectId["table:".Length..];
            var dot = rest.IndexOf('.');
            if (dot > 0)
            {
                schema = rest[..dot];
                table = rest[(dot + 1)..];
            }
        }

        var m = new MutableTable
        {
            ObjectId = record.ObjectId,
            Schema = schema,
            Table = table!,
            Classification = TableInventoryClassification.ApplicationOrUnknown
        };

        if (string.IsNullOrWhiteSpace(record.SummaryJson))
        {
            return m;
        }

        try
        {
            using var doc = JsonDocument.Parse(record.SummaryJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("classification", out var c) && c.ValueKind == JsonValueKind.String)
            {
                m.Classification = c.GetString() ?? m.Classification;
            }

            if (root.TryGetProperty("isMsShipped", out var ms))
            {
                m.IsMsShipped = ms.ValueKind == JsonValueKind.True
                    || (ms.ValueKind == JsonValueKind.String && ms.GetString() is "true" or "1");
            }

            if (root.TryGetProperty("inInstallationDictionary", out var inDic))
            {
                m.InInstallationDictionary = inDic.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null => null,
                    JsonValueKind.String when bool.TryParse(inDic.GetString(), out var b) => b,
                    _ => null
                };
            }

            m.ColumnCount = ReadInt(root, "columnCount") ?? ReadInt(root, "columns") ?? 0;
            m.UserFieldCount = ReadInt(root, "userFieldCount") ?? 0;
            m.RowCount = ReadLong(root, "rowCount");
            m.SizeKb = ReadLong(root, "sizeKb") ?? ReadLong(root, "reservedKb");
        }
        catch
        {
            // ignore malformed summary
        }

        return m;
    }

    private static int? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var p))
        {
            return null;
        }

        return p.ValueKind switch
        {
            JsonValueKind.Number when p.TryGetInt32(out var i) => i,
            JsonValueKind.String when int.TryParse(p.GetString(), out var i) => i,
            _ => null
        };
    }

    private static long? ReadLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var p))
        {
            return null;
        }

        return p.ValueKind switch
        {
            JsonValueKind.Number when p.TryGetInt64(out var i) => i,
            JsonValueKind.String when long.TryParse(p.GetString(), out var i) => i,
            _ => null
        };
    }

    private sealed class MutableTable
    {
        public required string ObjectId { get; init; }
        public required string Schema { get; init; }
        public required string Table { get; init; }
        public string? Classification { get; set; }
        public bool IsMsShipped { get; set; }
        public int ColumnCount { get; set; }
        public int UserFieldCount { get; set; }
        public long? RowCount { get; set; }
        public long? SizeKb { get; set; }
        public bool? InInstallationDictionary { get; set; }
    }
}
