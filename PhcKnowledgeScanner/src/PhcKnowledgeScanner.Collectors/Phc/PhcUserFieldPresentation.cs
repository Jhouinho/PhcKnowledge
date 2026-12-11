using System.Globalization;
using System.Text;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Apresentação alinhada ao ecrã PHC «Campos do Utilizador» (<c>dbo.campos</c> / colunas <c>u_*</c>).
/// </summary>
public static class PhcUserFieldPresentation
{
    public static string FormatDestino(object? value)
    {
        var code = NormalizeCode(value);
        return code switch
        {
            "1" => "1 — Só Tabela",
            "2" => "2 — Virtual",
            "3" => "3 — Tabela e lista",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string FormatTipoCampo(object? value)
    {
        var code = (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Trim().ToUpperInvariant();
        return code switch
        {
            "C" => "C — Caractere",
            "M" => "M — Memo",
            "N" => "N — Numérico",
            "L" => "L — Lógico",
            "D" => "D — Data",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string BuildCamposBody(
        string stamp,
        string tabela,
        string nomeCampo,
        string titulo,
        object? destino,
        object? inactivo,
        object? tipo,
        object? comprimento,
        object? decimais,
        string? picture,
        string? expressao,
        string? valores,
        object? visivelGrelha = null,
        string? modoVisualizacao = null)
    {
        var fisico = string.IsNullOrWhiteSpace(nomeCampo)
            ? "(n/d)"
            : nomeCampo.StartsWith("u_", StringComparison.OrdinalIgnoreCase)
                ? nomeCampo
                : "u_" + nomeCampo;

        var body = new StringBuilder();
        body.AppendLine("Campo do utilizador — Framework PHC (Desktop)");
        body.AppendLine("Origem: dbo.campos");
        body.AppendLine();
        body.AppendLine($"Tabela: {(string.IsNullOrWhiteSpace(tabela) ? "(n/d)" : tabela)}");
        body.AppendLine($"Nome do campo: {(string.IsNullOrWhiteSpace(nomeCampo) ? "(n/d)" : nomeCampo)}");
        body.AppendLine($"Título do campo: {(string.IsNullOrWhiteSpace(titulo) ? "(sem título)" : titulo)}");
        body.AppendLine($"Campo físico: {fisico}");
        body.AppendLine($"Destino: {FormatDestino(destino)}");
        body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
        if (!string.IsNullOrWhiteSpace(stamp))
        {
            body.AppendLine($"Stamp: {stamp.Replace(',', '.')}");
        }

        body.AppendLine();
        body.AppendLine("--- Dados principais ---");
        body.AppendLine($"Tipo de campo: {FormatTipoCampo(tipo)}");
        if (comprimento is not null && !string.IsNullOrWhiteSpace(Convert.ToString(comprimento)))
        {
            body.AppendLine($"Comprimento: {NormalizeCode(comprimento)}");
        }

        if (decimais is not null && !string.IsNullOrWhiteSpace(Convert.ToString(decimais)))
        {
            body.AppendLine($"Decimais: {NormalizeCode(decimais)}");
        }

        if (!string.IsNullOrWhiteSpace(picture))
        {
            body.AppendLine($"Picture: {picture}");
        }

        if (visivelGrelha is not null)
        {
            body.AppendLine($"Visível na grelha: {(IsPhcTrue(visivelGrelha) ? "Sim" : "Não")}");
        }

        if (!string.IsNullOrWhiteSpace(modoVisualizacao))
        {
            body.AppendLine($"Modo Visualização: {modoVisualizacao}");
        }

        body.AppendLine();
        if (!string.IsNullOrWhiteSpace(expressao))
        {
            body.AppendLine("--- Expressão em TRANSACT SQL ---");
            body.AppendLine(expressao.TrimEnd());
            body.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(valores))
        {
            body.AppendLine("--- Lista de Valores ---");
            body.AppendLine(valores.TrimEnd());
            body.AppendLine();
        }

        return body.ToString();
    }

    public static string BuildPhysicalBody(
        string schema,
        string table,
        string column,
        string typeName,
        int maxLength,
        byte precision,
        byte scale,
        bool isNullable)
    {
        var nomeLogico = column.StartsWith("u_", StringComparison.OrdinalIgnoreCase)
            ? column[2..]
            : column;

        var body = new StringBuilder();
        body.AppendLine("Campo do utilizador — coluna física (sys.columns)");
        body.AppendLine("Nota: metadados do ecrã «Campos do Utilizador» estão em dbo.campos.");
        body.AppendLine();
        body.AppendLine($"Tabela: {table}");
        body.AppendLine($"Nome do campo: {nomeLogico}");
        body.AppendLine($"Campo físico: {column}");
        body.AppendLine($"Schema: {schema}");
        body.AppendLine();
        body.AppendLine("--- Dados técnicos SQL ---");
        body.AppendLine($"Tipo SQL: {typeName}");
        body.AppendLine($"max_length: {maxLength}");
        body.AppendLine($"precision: {precision}");
        body.AppendLine($"scale: {scale}");
        body.AppendLine($"nullable: {(isNullable ? "Sim" : "Não")}");
        body.AppendLine();
        return body.ToString();
    }

    public static string? FormatLegacyDump(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (text.Contains("* CAMPO UTILIZADOR", StringComparison.Ordinal))
        {
            string? schema = null, tabela = null, coluna = null, tipo = null,
                maxLength = null, precision = null, scale = null, nullable = null;
            foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                if (!raw.StartsWith('*'))
                {
                    continue;
                }

                var body = raw.TrimStart('*').Trim();
                var idx = body.IndexOf(':');
                if (idx <= 0)
                {
                    continue;
                }

                var key = body[..idx].Trim().ToLowerInvariant();
                var val = body[(idx + 1)..].Trim();
                switch (key)
                {
                    case "schema": schema = val; break;
                    case "tabela": tabela = val; break;
                    case "coluna": coluna = val; break;
                    case "tipo": tipo = val; break;
                    case "max_length": maxLength = val; break;
                    case "precision": precision = val; break;
                    case "scale": scale = val; break;
                    case "nullable": nullable = val; break;
                }
            }

            _ = short.TryParse(maxLength, out var ml);
            _ = byte.TryParse(precision, out var pr);
            _ = byte.TryParse(scale, out var sc);
            var isNull = string.Equals(nullable, "True", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(nullable, "Sim", StringComparison.OrdinalIgnoreCase);
            return BuildPhysicalBody(
                schema ?? "dbo",
                tabela ?? "",
                coluna ?? "",
                tipo ?? "",
                ml,
                pr,
                sc,
                isNull);
        }

        if (!text.Contains("* CAMPO", StringComparison.Ordinal))
        {
            return text;
        }

        string? stamp = null, tabela2 = null, nomecampo = null, titulo = null, tipo2 = null,
            destino = null, comprimento = null, decimais = null, picture = null, estado = null;
        string? expressao = null, valores = null;
        string? current = null;
        var buf = new StringBuilder();

        void Flush()
        {
            if (current is null)
            {
                return;
            }

            var content = buf.ToString().TrimEnd();
            if (current.Contains("expressao", StringComparison.OrdinalIgnoreCase))
            {
                expressao = content;
            }
            else if (current.Contains("valores", StringComparison.OrdinalIgnoreCase))
            {
                valores = content;
            }

            current = null;
            buf.Clear();
        }

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (raw.StartsWith("*===", StringComparison.Ordinal))
            {
                Flush();
                current = raw.Trim('*', '=', ' ');
                continue;
            }

            if (current is not null)
            {
                buf.AppendLine(raw);
                continue;
            }

            if (!raw.StartsWith('*'))
            {
                continue;
            }

            var body = raw.TrimStart('*').Trim();
            var idx = body.IndexOf(':');
            if (idx <= 0)
            {
                continue;
            }

            var key = body[..idx].Trim().ToLowerInvariant();
            var val = body[(idx + 1)..].Trim();
            switch (key)
            {
                case "stamp": stamp = val; break;
                case "tabela": tabela2 = val; break;
                case "nomecampo": nomecampo = val; break;
                case "titulo": titulo = val; break;
                case "tipo": tipo2 = val; break;
                case "destino": destino = val; break;
                case "comprimento":
                case "size":
                case "tamanho": comprimento = val; break;
                case "decimais": decimais = val; break;
                case "picture": picture = val; break;
                case "estado": estado = val; break;
                case "inactivo":
                    if (estado is null)
                    {
                        estado = IsPhcTrue(val) ? "Inactivo" : "Activo";
                    }

                    break;
            }
        }

        Flush();
        return BuildCamposBody(
            stamp ?? "",
            tabela2 ?? "",
            nomecampo ?? "",
            titulo ?? "",
            destino,
            estado is null ? (object?)false : estado.Contains("Inact", StringComparison.OrdinalIgnoreCase),
            tipo2,
            comprimento,
            decimais,
            picture,
            expressao,
            valores);
    }

    private static string NormalizeCode(object? value)
    {
        if (value is null or DBNull)
        {
            return "";
        }

        try
        {
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture)
                .ToString("0", CultureInfo.InvariantCulture);
        }
        catch
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
        }
    }

    private static bool IsPhcTrue(object? value)
    {
        if (value is null or DBNull)
        {
            return false;
        }

        return value switch
        {
            bool b => b,
            byte or short or int or long or float or double or decimal => Convert.ToDecimal(value) != 0,
            string s => !string.Equals(s.Trim(), "False", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(s.Trim(), "0", StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(s.Trim(), "True", StringComparison.OrdinalIgnoreCase)
                            || (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d != 0)
                            || PhcActivityState.IsInactive(s)),
            _ => IsPhcTrue(Convert.ToString(value, CultureInfo.InvariantCulture))
        };
    }
}
