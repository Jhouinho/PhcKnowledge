using PhcKnowledgeScanner.Collectors.Phc;

namespace PhcKnowledgeScanner.Tests;

public sealed class FormcPropParserTests
{
    [Fact]
    public void Parses_Ecoinside_Scl_Grid_Auxiliar_Prop()
    {
        var prop =
            """
            AltHeight=.F.
            AltWidth=.F.
            Left=36
            Name='GRID_AUXILIAR'
            UdcTabIndex=1
            Top=292
            udcVisible=.F.
            <«LARGEPROP_INI»> Xexpressao
            "Iif(EventosExe("HCA_FUNCIONALIDADES","Consultar",.F.),"","")
            Iif(EventosExe("HCA_FUNCOES","Consultar",.F.),"","")
             
            IIF(EventosExe("HCA_CCMAIL","Consultar",.f.),"","")"
            <«LARGEPROP_FIM»> Xexpressao
            """;

        var parsed = FormcPropParser.Parse(prop);

        Assert.False(parsed.UdcVisible);
        Assert.False(string.IsNullOrWhiteSpace(parsed.Xexpressao));
        Assert.True(parsed.IsHiddenWithCode);
        Assert.Contains("HCA_FUNCIONALIDADES", parsed.Xexpressao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HCA_FUNCOES", parsed.Xexpressao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HCA_CCMAIL", parsed.Xexpressao, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parses_Hidden_Grid_Without_EventosExe()
    {
        var prop =
            """
            udcVisible=.F.
            Xexpressao
            "DoSomething()"
            Xexpressao
            """;

        var parsed = FormcPropParser.Parse(prop);

        Assert.True(parsed.IsHiddenWithCode);
        Assert.Equal("DoSomething()", parsed.Xexpressao);
    }

    [Fact]
    public void ExtractDesignProps_Reads_Common_Vfp_Keys()
    {
        var prop =
            """
            Left=36
            Name='GRID_AUXILIAR'
            Top=292
            Width=400
            Height=120
            Caption="Auxiliar"
            ControlSource=ft.u_email
            udcVisible=.F.
            """;

        var props = FormcPropParser.ExtractDesignProps(prop);

        Assert.Equal("GRID_AUXILIAR", props["Name"]);
        Assert.Equal("Auxiliar", props["Caption"]);
        Assert.Equal("36", props["Left"]);
        Assert.Equal("292", props["Top"]);
        Assert.Equal("ft.u_email", props["ControlSource"]);
    }
}
