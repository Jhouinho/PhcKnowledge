namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Pacotes / ISV conhecidos em BDs PHC (não são lixo residual nem custom ad hoc).
/// </summary>
public static class PhcKnownAddonCatalog
{
    /// <summary>Syslog KApps — tabelas <c>u_kapps*</c> / <c>u_KApps_*</c>.</summary>
    public const string SyslogKapps = "Syslog KApps";

    public static bool IsSyslogKappsTable(string? tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return false;
        }

        return tableName.Trim().StartsWith("u_kapps", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetPackageLabel(string? tableName, out string label)
    {
        if (IsSyslogKappsTable(tableName))
        {
            label = SyslogKapps;
            return true;
        }

        label = "";
        return false;
    }

    public static bool IsKnownAddon(string? tableName) => TryGetPackageLabel(tableName, out _);
}
