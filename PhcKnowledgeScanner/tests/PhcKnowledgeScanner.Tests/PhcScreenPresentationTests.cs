using PhcKnowledgeScanner.Collectors.Phc;

namespace PhcKnowledgeScanner.Tests;

public class PhcScreenPresentationTests
{
    [Fact]
    public void UserRule_legacy_brule_uses_phc_labels()
    {
        var legacy =
            """
            * BRULE
            * stamp: ADM1
            * tabela: FT
            * mensagem: Erro
            * descricao: compostos
            * inactivo: True

            RETURN .f.
            """;
        var text = PhcUserRulePresentation.FormatLegacyDump(legacy);
        Assert.Contains("Regra do utilizador", text);
        Assert.Contains("Tabela: FT", text);
        Assert.Contains("Descrição: compostos", text);
        Assert.Contains("Mensagem em caso de erro", text);
        Assert.Contains("RETURN .f.", text);
    }

    [Fact]
    public void DefaultValue_maps_tipo_e_quando()
    {
        Assert.Contains("comando xbase", PhcDefaultValuePresentation.FormatTipo(2));
        Assert.Contains("manda gravar", PhcDefaultValuePresentation.FormatQuando(2));
    }

    [Fact]
    public void DefaultValue_legacy_udefs_rewrites_headers()
    {
        var legacy =
            """
            * UDEFS
            * stamp: ADM1
            * tabela: FT
            * campo: FT.SITE
            * descricao: compostos
            * tipo: 2
            * quando: 2
            * inactivo: False

            *=== XBASE (xbase) ===
            Local msel
            """;
        var text = PhcDefaultValuePresentation.FormatLegacyDump(legacy);
        Assert.Contains("Valor por defeito", text);
        Assert.Contains("Campo: FT.SITE", text);
        Assert.Contains("comando xbase", text);
        Assert.Contains("manda gravar", text);
        Assert.Contains("Local msel", text);
    }

    [Fact]
    public void InfoPanel_body_shows_table_pages_and_description()
    {
        var body = PhcInfoPanelPresentation.BuildPanelBody(
            "ADM1",
            "12",
            "PDU_ABC",
            "Dashboard vendas",
            "Comercial",
            "",
            "bo",
            0,
            1,
            0,
            [
                new PhcInfoPanelPresentation.PageRow("P1", "Resumo", "PAG1", "1", "bo", false),
                new PhcInfoPanelPresentation.PageRow("P2", "Detalhe", "PAG2", "2", "bi", true)
            ]);
        Assert.Contains("Painel de informação", body);
        Assert.Contains("Descrição: Dashboard vendas", body);
        Assert.Contains("Tabela principal: bo", body);
        Assert.Contains("Grupo: Comercial", body);
        Assert.Contains("[1] Resumo", body);
        Assert.Contains("[2] Detalhe", body);
        Assert.Contains("Privada: Sim", body);
    }

    [Fact]
    public void InfoPanel_legacy_pdu_dump_rewrites_labels()
    {
        var legacy =
            """
            * PDU (Painel de informação)
            * stamp: ADM1
            * pduid: 3
            * sysnmpdu: PDU_XYZ
            * descricao: Painel stocks
            * grupo: Stocks
            * pnome:
            * tabela: st
            * hide: 0
            * modal: 0
            * estado: Activo
            * inactivo: False
            """;
        var text = PhcInfoPanelPresentation.FormatLegacyDump(legacy);
        Assert.Contains("Painel de informação — Framework PHC", text);
        Assert.Contains("Descrição: Painel stocks", text);
        Assert.Contains("Tabela principal: st", text);
        Assert.Contains("Nome de sistema: PDU_XYZ", text);
    }

    [Fact]
    public void UserField_campos_body_matches_phc_screen()
    {
        var body = PhcUserFieldPresentation.BuildCamposBody(
            "ADM1",
            "CL",
            "EmailFin",
            "EmailFin",
            3,
            false,
            "C",
            150,
            0,
            null,
            null,
            null);
        Assert.Contains("Tabela: CL", body);
        Assert.Contains("Nome do campo: EmailFin", body);
        Assert.Contains("Campo físico: u_EmailFin", body);
        Assert.Contains("Tabela e lista", body);
        Assert.Contains("Caractere", body);
        Assert.Contains("Comprimento: 150", body);
    }
}
