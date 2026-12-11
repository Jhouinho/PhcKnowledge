using System.Globalization;
using System.Text;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Apresentação alinhada ao ecrã PHC «Regras do utilizador» (<c>dbo.brule</c> / <c>dbo.ebrule</c>).
/// </summary>
public static class PhcUserRulePresentation
{
    public static string FormatGrau(object? value)
    {
        var code = NormalizeCode(value);
        return code switch
        {
            "1" => "1 — Não deixa gravar o registo",
            "2" => "2 — Avisa da violação da regra, mas deixa gravar",
            "3" => "3 — Não deixa apagar o registo",
            "4" => "4 — Avisa da violação da regra, mas deixa apagar",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string BuildBody(
        string origem,
        string stamp,
        string tabela,
        string descricao,
        string mensagem,
        object? inactivo,
        string expressao,
        string? ecran = null,
        string? noInterno = null,
        string? ordem = null,
        object? grau = null,
        object? programa = null,
        object? filtro = null,
        object? mapas = null)
    {
        var web = origem.Contains("Web", StringComparison.OrdinalIgnoreCase);
        var body = new StringBuilder();
        body.AppendLine($"Regra do utilizador — Framework PHC ({origem})");
        body.AppendLine(web ? "Origem: dbo.ebrule" : "Origem: dbo.brule");
        body.AppendLine();
        body.AppendLine($"Tabela: {(string.IsNullOrWhiteSpace(tabela) ? "(n/d)" : tabela)}");
        body.AppendLine($"Descrição: {(string.IsNullOrWhiteSpace(descricao) ? "(sem descrição)" : descricao)}");
        if (!string.IsNullOrWhiteSpace(noInterno))
        {
            body.AppendLine($"Nº Interno: {noInterno}");
        }

        body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
        if (filtro is not null)
        {
            body.AppendLine($"Filtro: {(IsPhcTrue(filtro) ? "Sim" : "Não")}");
        }

        if (mapas is not null)
        {
            body.AppendLine($"Mapas Definidos: {(IsPhcTrue(mapas) ? "Sim" : "Não")}");
        }

        body.AppendLine($"Stamp: {NormalizeStamp(stamp)}");
        body.AppendLine();
        body.AppendLine("--- Dados principais ---");
        if (!string.IsNullOrWhiteSpace(ecran))
        {
            body.AppendLine($"Ecrã: {ecran}");
        }

        if (!string.IsNullOrWhiteSpace(ordem))
        {
            body.AppendLine($"Ordem: {ordem}");
        }

        if (grau is not null)
        {
            body.AppendLine($"Grau de fatalidade: {FormatGrau(grau)}");
        }

        if (programa is not null)
        {
            body.AppendLine($"A expressão é um programa: {(IsPhcTrue(programa) ? "Sim" : "Não")}");
        }

        body.AppendLine();
        body.AppendLine("--- Mensagem em caso de erro ---");
        body.AppendLine(string.IsNullOrWhiteSpace(mensagem) ? "(sem mensagem)" : mensagem.TrimEnd());
        body.AppendLine();
        if (!string.IsNullOrWhiteSpace(expressao))
        {
            body.AppendLine("--- Expressão em XBASE ---");
            body.AppendLine(expressao.TrimEnd());
            body.AppendLine();
        }

        return body.ToString();
    }

    public static string? FormatLegacyDump(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        var web = text.Contains("* EBRULE", StringComparison.Ordinal);
        if (!text.Contains("* BRULE", StringComparison.Ordinal) && !web)
        {
            return text;
        }

        string? stamp = null, tabela = null, ecran = null, mensagem = null, descricao = null,
            grau = null, estado = null, no = null, ordem = null, programa = null;
        var code = new StringBuilder();
        var inCode = false;

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw;
            if (!inCode && line.StartsWith('*'))
            {
                var body = line.TrimStart('*').Trim();
                if (body.StartsWith("BRULE", StringComparison.OrdinalIgnoreCase)
                    || body.StartsWith("EBRULE", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(body))
                {
                    continue;
                }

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
                    case "ecran": ecran = val; break;
                    case "mensagem": mensagem = val; break;
                    case "descricao": descricao = val; break;
                    case "grau": grau = val; break;
                    case "estado": estado = val; break;
                    case "ordem": ordem = val; break;
                    case "no":
                    case "ninterno": no = val; break;
                    case "pdescricao":
                    case "programa": programa = val; break;
                    case "inactivo":
                    case "inativa":
                        if (estado is null)
                        {
                            estado = IsPhcTrue(val) ? "Inactivo" : "Activo";
                        }

                        break;
                }

                continue;
            }

            inCode = true;
            code.AppendLine(line);
        }

        return BuildBody(
            web ? "Web" : "Desktop",
            stamp ?? "",
            tabela ?? "",
            descricao ?? "",
            mensagem ?? "",
            estado is null ? (object?)false : estado.Contains("Inact", StringComparison.OrdinalIgnoreCase),
            code.ToString().TrimEnd(),
            ecran,
            no,
            ordem,
            grau,
            programa);
    }

    private static string NormalizeStamp(string stamp) =>
        string.IsNullOrWhiteSpace(stamp) ? "(n/d)" : stamp.Replace(',', '.');

    private static string NormalizeCode(object? value)
    {
        if (value is null or DBNull)
        {
            return "";
        }

        if (value is IFormattable)
        {
            try
            {
                return Convert.ToDecimal(value, CultureInfo.InvariantCulture)
                    .ToString("0", CultureInfo.InvariantCulture);
            }
            catch
            {
                // fall through
            }
        }

        var s = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            || decimal.TryParse(s, NumberStyles.Any, CultureInfo.GetCultureInfo("pt-PT"), out d))
        {
            return d.ToString("0", CultureInfo.InvariantCulture);
        }

        return s;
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
                            || string.Equals(s.Trim(), ".t.", StringComparison.OrdinalIgnoreCase)
                            || PhcActivityState.IsInactive(s)
                            || (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d != 0)),
            _ => IsPhcTrue(Convert.ToString(value, CultureInfo.InvariantCulture))
        };
    }
}
