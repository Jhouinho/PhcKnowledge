using System.Globalization;
using System.Text;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Apresentação alinhada ao ecrã PHC «Valores por defeito» (<c>dbo.udefs</c> / <c>dbo.eudefs</c>).
/// </summary>
public static class PhcDefaultValuePresentation
{
    public static string FormatTipo(object? value)
    {
        var code = NormalizeCode(value);
        return code switch
        {
            "1" => "1 — determinado valor",
            "2" => "2 — comando xbase",
            "3" => "3 — comando transact-sql",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string FormatQuando(object? value)
    {
        var code = NormalizeCode(value);
        return code switch
        {
            "1" => "1 — assim que começa a introduzir",
            "2" => "2 — apenas quando manda gravar",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string BuildBody(
        string origem,
        string stamp,
        string tabela,
        string campo,
        string descricao,
        object? tipo,
        object? quando,
        object? inactivo,
        string? valorc,
        string? xbase,
        string? transact,
        string? defsql,
        string? ecran = null,
        string? noInterno = null,
        object? programa = null,
        object? atualizaAlteracao = null)
    {
        var web = origem.Contains("Web", StringComparison.OrdinalIgnoreCase);
        var body = new StringBuilder();
        body.AppendLine($"Valor por defeito — Framework PHC ({origem})");
        body.AppendLine(web ? "Origem: dbo.eudefs" : "Origem: dbo.udefs");
        body.AppendLine();
        body.AppendLine($"Tabela: {(string.IsNullOrWhiteSpace(tabela) ? "(n/d)" : tabela)}");
        body.AppendLine($"Campo: {(string.IsNullOrWhiteSpace(campo) ? "(n/d)" : campo)}");
        body.AppendLine($"Descrição: {(string.IsNullOrWhiteSpace(descricao) ? "(sem descrição)" : descricao)}");
        if (!string.IsNullOrWhiteSpace(noInterno))
        {
            body.AppendLine($"Nº Interno: {noInterno}");
        }

        body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
        body.AppendLine($"Stamp: {NormalizeStamp(stamp)}");
        body.AppendLine();
        body.AppendLine("--- Dados principais ---");
        if (!string.IsNullOrWhiteSpace(ecran))
        {
            body.AppendLine($"Ecrã: {ecran}");
        }

        body.AppendLine($"Origem do valor: {FormatTipo(tipo)}");
        body.AppendLine($"Quando: {FormatQuando(quando)}");
        if (programa is not null)
        {
            body.AppendLine($"O comando xbase é um programa: {(IsPhcTrue(programa) ? "Sim" : "Não")}");
        }

        // defsql no PHC Desktop é tipicamente o flag «é um default no server».
        if (!string.IsNullOrWhiteSpace(defsql)
            && (defsql.Trim() is "0" or "1"
                || string.Equals(defsql.Trim(), "True", StringComparison.OrdinalIgnoreCase)
                || string.Equals(defsql.Trim(), "False", StringComparison.OrdinalIgnoreCase)))
        {
            body.AppendLine($"É um default no server: {(IsPhcTrue(defsql) ? "Sim" : "Não")}");
        }

        if (atualizaAlteracao is not null)
        {
            body.AppendLine($"Também atualiza na alteração: {(IsPhcTrue(atualizaAlteracao) ? "Sim" : "Não")}");
        }

        body.AppendLine();

        AppendSection(body, "Determinado valor", valorc);
        AppendSection(body, web ? "Comando VB.NET / expressão" : "Comando xbase", xbase);
        AppendSection(body, "Comando transact-sql", transact);
        if (!string.IsNullOrWhiteSpace(defsql)
            && defsql.Trim() is not ("0" or "1")
            && !string.Equals(defsql.Trim(), "True", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(defsql.Trim(), "False", StringComparison.OrdinalIgnoreCase))
        {
            AppendSection(body, "defsql", defsql);
        }

        return body.ToString();
    }

    public static string? FormatLegacyDump(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        var web = text.Contains("* EUDEFS", StringComparison.Ordinal);
        if (!text.Contains("* UDEFS", StringComparison.Ordinal) && !web)
        {
            return text;
        }

        string? stamp = null, tabela = null, campo = null, ecran = null, descricao = null,
            tipo = null, quando = null, estado = null, no = null, programa = null;
        string? valorc = null, xbase = null, transact = null, defsql = null, expvb = null;
        string? current = null;
        var buf = new StringBuilder();

        void Flush()
        {
            if (current is null)
            {
                return;
            }

            var content = buf.ToString().TrimEnd();
            switch (current)
            {
                case "valorc": valorc = content; break;
                case "xbase": xbase = content; break;
                case "transact": transact = content; break;
                case "defsql": defsql = content; break;
                case "expvb": expvb = content; break;
            }

            current = null;
            buf.Clear();
        }

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw;
            if (line.StartsWith("*===", StringComparison.Ordinal))
            {
                Flush();
                var title = line.Trim('*', '=', ' ').ToLowerInvariant();
                if (title.Contains("valorc", StringComparison.Ordinal)) current = "valorc";
                else if (title.Contains("xbase", StringComparison.Ordinal)) current = "xbase";
                else if (title.Contains("transact", StringComparison.Ordinal)) current = "transact";
                else if (title.Contains("defsql", StringComparison.Ordinal)) current = "defsql";
                else if (title.Contains("expvb", StringComparison.Ordinal)) current = "expvb";
                else current = title;
                continue;
            }

            if (current is not null)
            {
                buf.AppendLine(line);
                continue;
            }

            if (!line.StartsWith('*'))
            {
                continue;
            }

            var body = line.TrimStart('*').Trim();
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
                case "tabela": tabela = val; break;
                case "campo": campo = val; break;
                case "ecran": ecran = val; break;
                case "descricao": descricao = val; break;
                case "tipo": tipo = val; break;
                case "quando": quando = val; break;
                case "estado": estado = val; break;
                case "no":
                case "ninterno": no = val; break;
                case "pdescricao":
                case "programa": programa = val; break;
                case "inactivo":
                    if (estado is null)
                    {
                        estado = IsPhcTrue(val) ? "Inactivo" : "Activo";
                    }

                    break;
            }
        }

        Flush();

        return BuildBody(
            web ? "Web" : "Desktop",
            stamp ?? "",
            tabela ?? "",
            campo ?? "",
            descricao ?? "",
            tipo,
            quando,
            estado is null ? (object?)false : estado.Contains("Inact", StringComparison.OrdinalIgnoreCase),
            valorc,
            web ? expvb : xbase,
            transact,
            defsql,
            ecran,
            no,
            programa);
    }

    private static void AppendSection(StringBuilder body, string title, string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        body.AppendLine($"--- {title} ---");
        body.AppendLine(content.TrimEnd());
        body.AppendLine();
    }

    private static string NormalizeStamp(string stamp) =>
        string.IsNullOrWhiteSpace(stamp) ? "(n/d)" : stamp.Replace(',', '.');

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
            var s = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
            if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
                || decimal.TryParse(s, NumberStyles.Any, CultureInfo.GetCultureInfo("pt-PT"), out d))
            {
                return d.ToString("0", CultureInfo.InvariantCulture);
            }

            return s;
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
