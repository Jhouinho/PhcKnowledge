using System.Reflection;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Catálogo conservador de tabelas PHC oficiais (amostra / dic parcial) para
/// métricas de classificação no Dashboard (<c>OfficialTableHits</c>).
/// <para>
/// Não usar como critério de lixo: a ausência de um nome aqui é normal
/// (o ficheiro tem ~80 entradas; o core PHC e as instalações têm muitas mais).
/// Lixo residual usa <see cref="DatabaseJunkHeuristics"/> + <c>dbo.dic</c> da instalação.
/// </para>
/// </summary>
public static class PhcOfficialTableCatalog
{
    private static readonly Lazy<HashSet<string>> Tables = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlySet<string> Names => Tables.Value;

    public static bool IsOfficial(string? tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return false;
        }

        return Tables.Value.Contains(tableName.Trim());
    }

    private static HashSet<string> Load()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(PhcOfficialTableCatalog).Assembly;
        var resource = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("phc_official_tables.txt", StringComparison.OrdinalIgnoreCase));

        if (resource is not null)
        {
            using var stream = asm.GetManifestResourceStream(resource);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    var name = line.Trim();
                    if (name.Length > 0 && !name.StartsWith('#'))
                    {
                        set.Add(name);
                    }
                }
            }
        }

        // Fallback mínimo se o recurso falhar.
        if (set.Count == 0)
        {
            foreach (var n in new[]
                     {
                         "st", "cl", "bo", "bi", "ft", "fi", "fo", "fn", "cc", "fl", "fc", "ag", "al", "ar", "be"
                     })
            {
                set.Add(n);
            }
        }

        return set;
    }
}
