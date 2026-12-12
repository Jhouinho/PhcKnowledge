using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class DatabaseHealthAnalyticsTests
{
    [Theory]
    [InlineData("bo_bak", true)]
    [InlineData("tmp_clientes", true)]
    [InlineData("u_artigos_20260318", true)]
    [InlineData("BACKUP_BO", true)]
    [InlineData("backupft", true)]
    [InlineData("BAK_CL", true)]
    [InlineData("st", false)]
    [InlineData("u_ordensproducao", false)]
    public void LooksLikeJunkName_matches_common_patterns(string name, bool expected)
        => Assert.Equal(expected, DatabaseJunkHeuristics.LooksLikeJunkName(name));

    [Theory]
    [InlineData("BACKUP_BO", true)]
    [InlineData("backup20240101", true)]
    [InlineData("BAK_FT", true)]
    [InlineData("BackUpbo300003", true)]
    [InlineData("bo_bak", false)]
    [InlineData("efatbackup", false)]
    public void IsBackupPrefixTable_matches_like_backup_percent(string name, bool expected)
        => Assert.Equal(expected, DatabaseJunkHeuristics.IsBackupPrefixTable(name));

    [Fact]
    public void AlertForColumnCount_uses_phc_255_limit()
    {
        Assert.Equal(255, SqlServerTableLimits.MaxColumns);
        Assert.Equal(ColumnLoadAlertLevel.Ok, DatabaseJunkHeuristics.AlertForColumnCount(100));
        Assert.Equal(ColumnLoadAlertLevel.Watch, DatabaseJunkHeuristics.AlertForColumnCount(128));
        Assert.Equal(ColumnLoadAlertLevel.High, DatabaseJunkHeuristics.AlertForColumnCount(192));
        Assert.Equal(ColumnLoadAlertLevel.Critical, DatabaseJunkHeuristics.AlertForColumnCount(230));
    }

    [Fact]
    public void IsUserFieldOnBackupTable_hides_u_star_on_BackUpbo_tables()
    {
        var now = DateTimeOffset.UtcNow;
        var onBackup = new TechnicalObjectRecord(
            "phc.user_field:dbo.BackUpbo300003.u_x",
            ObjectKind.PhcUserField,
            "u_x",
            "dbo.BackUpbo300003",
            "table:dbo.BackUpbo300003",
            "test",
            null,
            "{}",
            now);
        var onBo = new TechnicalObjectRecord(
            "phc.user_field:dbo.bo.u_x",
            ObjectKind.PhcUserField,
            "u_x",
            "dbo.bo",
            "table:dbo.bo",
            "test",
            null,
            "{}",
            now);

        Assert.True(DatabaseJunkHeuristics.IsUserFieldOnBackupTable(onBackup));
        Assert.False(DatabaseJunkHeuristics.IsUserFieldOnBackupTable(onBo));
        Assert.Equal("BackUpbo300003", DatabaseJunkHeuristics.TryUserFieldParentTableName(onBackup));
    }

    [Fact]
    public void Build_ranks_top_tables_and_flags_junk()
    {
        var now = DateTimeOffset.UtcNow;
        var objects = new List<TechnicalObjectRecord>
        {
            Table("dbo", "st", columnCount: 80, userFields: 5, sizeKb: 1200, now),
            Table("dbo", "bo_bak", columnCount: 40, userFields: 0, sizeKb: 50_000, now),
            Table("dbo", "BACKUP_FT", columnCount: 20, userFields: 0, sizeKb: 8_000, now),
            Table("dbo", "u_pesada", columnCount: 240, userFields: 120, sizeKb: 800, now),
            Table("dbo", "xyz_customapp", columnCount: 10, userFields: 0, sizeKb: 12_000, now),
            new(
                "phc.user_field:dbo.st.u_peso",
                ObjectKind.PhcUserField,
                "u_peso",
                "dbo.st",
                "table:dbo.st",
                "test",
                null,
                """{"table":"st","schema":"dbo"}""",
                now)
        };

        var report = DatabaseHealthAnalytics.Build(objects, topN: 20);

        Assert.Equal("u_pesada", report.TopTablesByColumnCount[0].Table);
        Assert.Equal(ColumnLoadAlertLevel.Critical, report.TopTablesByColumnCount[0].Alert);
        Assert.Contains(report.JunkCandidates, j => j.Table == "bo_bak");
        Assert.Contains(report.JunkCandidates, j => j.Table == "BACKUP_FT");
        // Sem dbo.dic: nomes sem padrão de lixo (ex. app custom) já não são lixo só por
        // estarem fora do catálogo embutido de ~80 tabelas.
        Assert.DoesNotContain(report.JunkCandidates, j => j.Table == "xyz_customapp");
        Assert.DoesNotContain(report.JunkCandidates, j => j.Table == "st");
        Assert.Equal(1, report.BackupPrefixTableCount);
        Assert.Equal("BACKUP_FT", report.JunkCandidates[0].Table);
        Assert.Contains(
            DatabaseJunkHeuristics.BuildBackupDropScripts(report.JunkCandidates),
            s => s.Contains("BACKUP_FT", StringComparison.OrdinalIgnoreCase));
        Assert.True(report.JunkTotalSizeKb >= 50_000);
        Assert.True(PhcOfficialTableCatalog.IsOfficial("st"));
    }

    [Fact]
    public void Build_flags_tables_missing_from_installation_dic()
    {
        var now = DateTimeOffset.UtcNow;
        var objects = new List<TechnicalObjectRecord>
        {
            Table("dbo", "st", columnCount: 80, userFields: 0, sizeKb: 100, now, inDic: true),
            Table("dbo", "zzleftover", columnCount: 10, userFields: 0, sizeKb: 9_000, now, inDic: false),
            Table("dbo", "u_ok", columnCount: 5, userFields: 0, sizeKb: 50, now, inDic: true),
        };

        var report = DatabaseHealthAnalytics.Build(objects);

        Assert.True(report.InstallationDictionaryAvailable);
        Assert.Equal(1, report.MissingFromInstallationDictionaryCount);
        Assert.Equal(9_000, report.MissingFromInstallationDictionarySizeKb);
        Assert.Contains(report.JunkCandidates, j =>
            j.Table == "zzleftover"
            && j.Reason.Contains("dbo.dic", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(report.JunkCandidates, j => j.Table == "st");
        Assert.DoesNotContain(report.JunkCandidates, j => j.Table == "u_ok");
    }

    [Theory]
    [InlineData("u_KApps_DossierLin")]
    [InlineData("u_kapps_Session_Docs")]
    [InlineData("u_Kapps_Terminals")]
    public void Syslog_kapps_tables_are_known_addon_not_junk(string tableName)
    {
        Assert.True(PhcKnownAddonCatalog.IsSyslogKappsTable(tableName));
        Assert.Null(DatabaseJunkHeuristics.DescribeJunkReason(
            tableName,
            isOfficial: false,
            isCustomU: true,
            isMsShipped: false,
            inInstallationDictionary: false));
    }

    [Fact]
    public void Build_excludes_syslog_kapps_from_junk_even_when_missing_from_dic()
    {
        var now = DateTimeOffset.UtcNow;
        var report = DatabaseHealthAnalytics.Build(
        [
            Table("dbo", "u_KApps_DossierLin", columnCount: 20, userFields: 0, sizeKb: 4_000, now, inDic: false),
            Table("dbo", "zzleftover", columnCount: 10, userFields: 0, sizeKb: 1_000, now, inDic: false)
        ]);

        Assert.DoesNotContain(report.JunkCandidates, j => j.Table.StartsWith("u_kapps", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(report.JunkCandidates, j => j.Table == "zzleftover");
    }

    [Fact]
    public void Without_installation_dic_does_not_flag_core_phc_tables_missing_from_embedded_catalog()
    {
        // sx/sa/sgc/bo2 estão fora de phc_official_tables.txt (~80 nomes) mas são core PHC.
        var now = DateTimeOffset.UtcNow;
        var report = DatabaseHealthAnalytics.Build(
        [
            Table("dbo", "sx", columnCount: 30, userFields: 0, sizeKb: 5_000, now),
            Table("dbo", "sa", columnCount: 20, userFields: 0, sizeKb: 2_000, now),
            Table("dbo", "sgc", columnCount: 10, userFields: 0, sizeKb: 100, now),
            Table("dbo", "bo2", columnCount: 40, userFields: 0, sizeKb: 800, now),
            Table("dbo", "tmp_scratch", columnCount: 5, userFields: 0, sizeKb: 50, now),
            Table("dbo", "BACKUP_CL", columnCount: 5, userFields: 0, sizeKb: 200, now),
        ]);

        Assert.False(report.InstallationDictionaryAvailable);
        Assert.DoesNotContain(report.JunkCandidates, j => j.Table is "sx" or "sa" or "sgc" or "bo2");
        Assert.Contains(report.JunkCandidates, j => j.Table == "tmp_scratch");
        Assert.Contains(report.JunkCandidates, j => j.Table == "BACKUP_CL");
        Assert.DoesNotContain(
            report.JunkCandidates,
            j => j.Reason.Contains("catálogo PHC oficial embutido", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Non_dbo_homonym_without_dic_flag_is_not_marked_missing_from_dictionary()
    {
        // Simula o collector: só dbo é cruzado com dbo.dic; archive.bo fica inDic=null.
        var now = DateTimeOffset.UtcNow;
        var report = DatabaseHealthAnalytics.Build(
        [
            Table("dbo", "bo", columnCount: 40, userFields: 0, sizeKb: 1_000, now, inDic: true),
            Table("archive", "bo", columnCount: 40, userFields: 0, sizeKb: 9_000, now, inDic: null),
            Table("dbo", "zzleftover", columnCount: 5, userFields: 0, sizeKb: 100, now, inDic: false)
        ]);

        Assert.DoesNotContain(report.JunkCandidates, j =>
            j.Schema.Equals("archive", StringComparison.OrdinalIgnoreCase)
            && j.Table.Equals("bo", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(report.JunkCandidates, j => j.Table == "zzleftover");
    }

    [Theory]
    [InlineData("sx", false, null)]
    [InlineData("te", false, null)]
    [InlineData("ml", false, null)]
    [InlineData("tmp_x", true, null)]
    [InlineData("copy_bo", true, null)]
    public void DescribeJunkReason_without_dic_uses_name_heuristics_only(
        string table,
        bool expectJunk,
        bool? inDic)
    {
        var reason = DatabaseJunkHeuristics.DescribeJunkReason(
            table,
            isOfficial: PhcOfficialTableCatalog.IsOfficial(table),
            isCustomU: TableInventoryClassification.IsCandidateCustomName(table),
            isMsShipped: false,
            inInstallationDictionary: inDic);

        if (expectJunk)
        {
            Assert.NotNull(reason);
        }
        else
        {
            Assert.Null(reason);
        }
    }

    private static TechnicalObjectRecord Table(
        string schema,
        string name,
        int columnCount,
        int userFields,
        long sizeKb,
        DateTimeOffset now,
        bool? inDic = null)
    {
        var classification = TableInventoryClassification.Classify(false, name);
        var inDicJson = inDic is null ? "null" : (inDic.Value ? "true" : "false");
        var summary =
            $$"""{"classification":"{{classification}}","isMsShipped":false,"columnCount":{{columnCount}},"userFieldCount":{{userFields}},"rowCount":10,"sizeKb":{{sizeKb}},"inInstallationDictionary":{{inDicJson}}}""";
        return new TechnicalObjectRecord(
            $"table:{schema}.{name}",
            ObjectKind.Table,
            name,
            schema,
            null,
            "test",
            null,
            summary,
            now);
    }
}
