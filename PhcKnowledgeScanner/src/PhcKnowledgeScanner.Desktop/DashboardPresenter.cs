using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PhcKnowledgeScanner.Abstractions.Inventory;
using PhcKnowledgeScanner.Abstractions.Workspace;

namespace PhcKnowledgeScanner.Desktop;

internal static class DashboardPresenter
{
    private static readonly Brush PanelInner = Brush("#1D2530");
    private static readonly Brush Accent = Brush("#71A9D6");
    private static readonly Brush AccentSoft = Brush("#A8C8E4");
    private static readonly Brush Ok = Brush("#73C7A0");
    private static readonly Brush Warn = Brush("#E4B66C");
    private static readonly Brush Danger = Brush("#DF8585");
    private static readonly Brush Muted = Brush("#8D9AAA");
    private static readonly Brush Text = Brush("#E8EDF3");
    private static readonly Brush BarTrack = Brush("#222C38");

    private static readonly HashSet<string> PersonalizationKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ObjectKind.PhcEvent,
        ObjectKind.PhcWebEvent,
        ObjectKind.PhcUserRule,
        ObjectKind.PhcWebUserRule,
        ObjectKind.PhcDefaultValue,
        ObjectKind.PhcWebDefaultValue,
        ObjectKind.PhcUserField,
        ObjectKind.PhcHotkey,
        ObjectKind.PhcWebScript,
        ObjectKind.PhcUserJavascript,
        ObjectKind.PhcWebCssJs,
        ObjectKind.PhcHiddenGrid,
        ObjectKind.PhcCustomScreen,
        ObjectKind.PhcInfoPanel,
        ObjectKind.PhcInfoPanelPage,
        ObjectKind.PhcUserTsqlFunction
    };

    private static readonly HashSet<string> StructureKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ObjectKind.Table,
        ObjectKind.PrimaryKey,
        ObjectKind.ForeignKey,
        ObjectKind.Trigger,
        ObjectKind.View,
        ObjectKind.StoredProcedure
    };

    public static void RenderEmpty(
        TextBlock installation,
        TextBlock status,
        TextBlock badge,
        Border badgeBorder,
        Panel kpi,
        TextBlock captureSummary,
        Panel topColumns,
        Panel junkTables,
        TextBlock junkSummary,
        Panel chartActivity,
        Panel chartPersonalizations,
        Panel chartStructure,
        TextBlock issuesSummary,
        ItemsControl issues,
        TextBlock? usageHeadline = null,
        TextBlock? usageNarrative = null,
        Panel? usageAlerts = null,
        Panel? usageSignals = null,
        Panel? usageModules = null,
        Panel? usageVolumes = null,
        TextBlock? usageConfidence = null,
        Panel? installMeta = null)
    {
        installation.Text = "Sem recolha ativa";
        status.Text = "Ligue-se a uma instalação e execute a recolha para ver o resumo.";
        badge.Text = "Aguardando";
        badge.Foreground = Muted;
        badgeBorder.Background = Brush("#222C38");
        captureSummary.Text = "Execute uma recolha para ver o resumo.";
        junkSummary.Text =
            "Inclui BACKUP%, cópias/testes e tabelas físicas ausentes do dbo.dic. Exclui pacotes conhecidos (ex.: Syslog KApps / u_kapps*).";
        kpi.Children.Clear();
        topColumns.Children.Clear();
        junkTables.Children.Clear();
        chartActivity.Children.Clear();
        chartPersonalizations.Children.Clear();
        chartStructure.Children.Clear();
        installMeta?.Children.Clear();
        topColumns.Children.Add(MutedNote("Sem dados — recolha em falta ou sem contagens de colunas."));
        junkTables.Children.Add(MutedNote("Sem dados."));
        chartActivity.Children.Add(MutedNote("Sem dados."));
        chartPersonalizations.Children.Add(MutedNote("Sem dados."));
        chartStructure.Children.Add(MutedNote("Sem dados."));
        ClearUsage(usageHeadline, usageNarrative, usageAlerts, usageSignals, usageModules, usageVolumes, usageConfidence);
        issuesSummary.Text = "";
        issues.ItemsSource = null;
    }

    public static void Render(
        WorkspaceSummary summary,
        IReadOnlyList<string> issueLines,
        IReadOnlyList<TechnicalObjectRecord> objects,
        TextBlock installation,
        TextBlock status,
        TextBlock badge,
        Border badgeBorder,
        Panel kpi,
        TextBlock captureSummary,
        Panel topColumns,
        Panel junkTables,
        TextBlock junkSummary,
        Panel chartActivity,
        Panel chartPersonalizations,
        Panel chartStructure,
        TextBlock issuesSummary,
        ItemsControl issues,
        Func<string, string> friendlyKind,
        TextBlock? usageHeadline = null,
        TextBlock? usageNarrative = null,
        Panel? usageAlerts = null,
        Panel? usageSignals = null,
        Panel? usageModules = null,
        Panel? usageVolumes = null,
        TextBlock? usageConfidence = null,
        Panel? installMeta = null)
    {
        installation.Text = summary.InstallationLabel;
        status.Text =
            $"Scan {summary.ScanId[..Math.Min(8, summary.ScanId.Length)]}… · " +
            $"Estado: {summary.Status} · Criado: {summary.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}";

        var (badgeText, badgeFg, badgeBg) = StatusStyle(summary);
        badge.Text = badgeText;
        badge.Foreground = badgeFg;
        badgeBorder.Background = badgeBg;

        var counts = summary.ObjectCounts;
        var total = counts.Values.Sum();
        var personalizationTotal = counts.Where(kv => PersonalizationKinds.Contains(kv.Key)).Sum(kv => kv.Value);
        var tables = CountOf(counts, ObjectKind.Table);
        // Excluir u_* em BACKUP%/BAK* do KPI (mesmo critério do Explorador/export).
        var userFields = objects.Count(o =>
            string.Equals(o.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase)
            && !DatabaseJunkHeuristics.IsUserFieldOnBackupTable(o));
        var events = CountOf(counts, ObjectKind.PhcEvent) + CountOf(counts, ObjectKind.PhcWebEvent);
        var rules = CountOf(counts, ObjectKind.PhcUserRule) + CountOf(counts, ObjectKind.PhcWebUserRule);
        var hiddenGrids = CountOf(counts, ObjectKind.PhcHiddenGrid);
        var infoPanels = CountOf(counts, ObjectKind.PhcInfoPanel) + CountOf(counts, ObjectKind.PhcInfoPanelPage);
        var health = DatabaseHealthAnalytics.Build(objects);

        captureSummary.Text =
            $"Recolhidos {total:N0} objectos · {personalizationTotal:N0} personalizações · " +
            $"{tables:N0} tabelas · {userFields:N0} campos u_* · {events:N0} eventos · {rules:N0} regras" +
            (hiddenGrids > 0 ? $" · {hiddenGrids:N0} grelhas ocultas" : string.Empty) +
            (infoPanels > 0 ? $" · {infoPanels:N0} painéis info" : string.Empty) +
            $". Catálogo PHC: {health.OfficialTableHits:N0} oficiais · {health.CustomTableCount:N0} u_* · " +
            $"{health.UnknownTableCount:N0} não classificadas. " +
            (summary.ErrorCount > 0
                ? $"Atenção: {summary.ErrorCount} erro(s) e {summary.WarningCount} aviso(s) na recolha."
                : summary.WarningCount > 0
                    ? $"{summary.WarningCount} aviso(s) na recolha."
                    : "Recolha sem erros.");

        kpi.Children.Clear();
        kpi.Children.Add(KpiCard("Objetos", total.ToString("N0"), "Inventário total", Accent));
        kpi.Children.Add(KpiCard("Personalizações", personalizationTotal.ToString("N0"), "Código / config PHC", AccentSoft));
        kpi.Children.Add(KpiCard("Tabelas", tables.ToString("N0"), $"{health.CustomTableCount} u_* · {health.UnknownTableCount} outras", Ok));
        kpi.Children.Add(KpiCard("Campos u_*", userFields.ToString("N0"), "Colunas de utilizador", Brush("#A8C8E4")));
        kpi.Children.Add(KpiCard("Eventos + regras", (events + rules).ToString("N0"), $"{events} eventos · {rules} regras", Warn));
        kpi.Children.Add(KpiCard(
            "Lixo candidato",
            health.JunkCandidates.Count.ToString("N0"),
            FormatSize(health.JunkTotalSizeKb) + " estimados",
            health.JunkCandidates.Count > 0 ? Danger : Ok));

        RenderInstallMeta(installMeta, StockDimensionAnalytics.Build(objects));
        RenderTopColumns(topColumns, health.TopTablesByColumnCount);
        RenderJunk(junkTables, junkSummary, health);
        RenderUsageProfile(
            DatabaseUsageProfileAnalytics.Build(objects),
            usageHeadline,
            usageNarrative,
            usageAlerts,
            usageSignals,
            usageModules,
            usageVolumes,
            usageConfidence);

        RenderActivityChart(chartActivity, objects, friendlyKind);

        RenderBarChart(
            chartPersonalizations,
            PersonalizationKinds
                .Select(k => (Label: friendlyKind(k), Count: CountOf(counts, k)))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => x.Count)
                .ToList(),
            Accent);

        RenderBarChart(
            chartStructure,
            StructureKinds
                .Select(k => (Label: friendlyKind(k), Count: CountOf(counts, k)))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => x.Count)
                .ToList(),
            Ok);

        issuesSummary.Text = issueLines.Count == 0
            ? "Nenhum aviso"
            : $"{issueLines.Count} item(ns) · {summary.WarningCount} warning · {summary.ErrorCount} error";
        issues.ItemsSource = issueLines.Count == 0
            ? new[] { "Sem avisos ou falhas nesta recolha." }
            : issueLines;
    }

    private static void RenderInstallMeta(Panel? host, StockDimensionProfile profile)
    {
        if (host is null)
        {
            return;
        }

        host.Children.Clear();
        foreach (var indicator in new[] { profile.Colors, profile.Sizes, profile.Lots })
        {
            host.Children.Add(DimensionChip(indicator));
        }

        host.Children.Add(new TextBlock
        {
            Text = profile.SourceNote,
            Foreground = Muted,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            MaxWidth = 720
        });
    }

    private static UIElement DimensionChip(StockDimensionIndicator indicator)
    {
        var (fg, bg, border) = DimensionStyle(indicator.State);
        var value = StockDimensionAnalytics.FormatState(indicator.State);
        var tip = indicator.Evidence;
        if (indicator.RequiresRecollection)
        {
            tip += " Nova recolha recomendada.";
        }

        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(new TextBlock
        {
            Text = indicator.Label,
            Foreground = Muted,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        stack.Children.Add(new TextBlock
        {
            Text = value,
            Foreground = fg,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        });

        var chip = new Border
        {
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 0, 8, 8),
            Child = stack,
            ToolTip = tip
        };
        return chip;
    }

    private static (Brush Fg, Brush Bg, Brush Border) DimensionStyle(StockDimensionState state) =>
        state switch
        {
            StockDimensionState.Used => (Ok, Brush("#1A2A20"), Brush("#2F5A40")),
            StockDimensionState.NotUsed => (Muted, Brush("#1A222C"), Brush("#2B3542")),
            StockDimensionState.Absent => (Muted, Brush("#181C22"), Brush("#2B3542")),
            _ => (Warn, Brush("#2A2414"), Brush("#5A4A2F"))
        };

    private static void RenderTopColumns(Panel host, IReadOnlyList<TableColumnLoadItem> rows)
    {
        host.Children.Clear();
        if (rows.Count == 0)
        {
            host.Children.Add(MutedNote("Sem contagens de colunas. Execute uma nova recolha (inventário de tabelas enriquecido)."));
            return;
        }

        host.Children.Add(new TextBlock
        {
            Text = $"Limite PHC: {SqlServerTableLimits.MaxColumns} campos/tabela · verde abaixo de 50% · amarelo ≥50% · laranja ≥75% · vermelho ≥90%",
            Foreground = Muted,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var max = Math.Max(1, rows.Max(r => r.ColumnCount));
        foreach (var row in rows)
        {
            var alertBrush = AlertBrush(row.Alert);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            var right = new TextBlock
            {
                Text = $"{row.ColumnCount:N0} cols · u_* {row.UserFieldCount:N0} · {row.PercentOfLimit:0}%",
                Foreground = alertBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(right, Dock.Right);
            header.Children.Add(right);
            header.Children.Add(new TextBlock
            {
                Text = UiTableNames.Format(row.Schema, row.Table),
                Foreground = Text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            host.Children.Add(header);

            var fillHost = new Grid { Height = 10 };
            fillHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(row.ColumnCount, 0.001), GridUnitType.Star) });
            fillHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(max - row.ColumnCount, 0.001), GridUnitType.Star) });
            var fill = new Border { Background = alertBrush, CornerRadius = new CornerRadius(3) };
            Grid.SetColumn(fill, 0);
            fillHost.Children.Add(fill);
            host.Children.Add(new Border
            {
                Background = BarTrack,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 0, 10),
                Child = fillHost
            });
        }
    }

    private static void ClearUsage(
        TextBlock? headline,
        TextBlock? narrative,
        Panel? alerts,
        Panel? signals,
        Panel? modules,
        Panel? volumes,
        TextBlock? confidence)
    {
        if (headline is not null)
        {
            headline.Text = "Sem perfil — execute uma recolha.";
        }

        if (narrative is not null)
        {
            narrative.Text = string.Empty;
        }

        if (confidence is not null)
        {
            confidence.Text = string.Empty;
        }

        alerts?.Children.Clear();
        signals?.Children.Clear();
        modules?.Children.Clear();
        volumes?.Children.Clear();
        modules?.Children.Add(MutedNote("Sem dados."));
        volumes?.Children.Add(MutedNote("Sem dados."));
    }

    private static void RenderUsageProfile(
        DatabaseUsageProfile profile,
        TextBlock? headline,
        TextBlock? narrative,
        Panel? alerts,
        Panel? signals,
        Panel? modules,
        Panel? volumes,
        TextBlock? confidence)
    {
        if (headline is null || narrative is null || signals is null || modules is null || volumes is null)
        {
            return;
        }

        headline.Text = profile.Headline;
        narrative.Text = profile.Narrative;
        if (confidence is not null)
        {
            confidence.Text =
                $"Personalização {profile.PersonalizationScore}/100 · {profile.ConfidenceNote}";
        }

        if (alerts is not null)
        {
            alerts.Children.Clear();
            if (profile.ConsistencyAlerts.Count > 0)
            {
                alerts.Children.Add(new TextBlock
                {
                    Text = "Alertas de inconsistência",
                    Foreground = Danger,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                foreach (var alert in profile.ConsistencyAlerts.Take(8))
                {
                    alerts.Children.Add(new Border
                    {
                        Background = Brush("#2A1A1A"),
                        BorderBrush = Brush("#5A3030"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(12, 8, 12, 8),
                        Margin = new Thickness(0, 0, 0, 8),
                        Child = new StackPanel
                        {
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = alert.Title,
                                    Foreground = Danger,
                                    FontWeight = FontWeights.SemiBold,
                                    FontSize = 12,
                                    TextWrapping = TextWrapping.Wrap
                                },
                                new TextBlock
                                {
                                    Text = alert.Detail,
                                    Foreground = SoftOrMuted(),
                                    FontSize = 11,
                                    TextWrapping = TextWrapping.Wrap,
                                    Margin = new Thickness(0, 4, 0, 0)
                                }
                            }
                        }
                    });
                }
            }
        }

        signals.Children.Clear();
        foreach (var signal in profile.Signals.Take(5))
        {
            signals.Children.Add(new TextBlock
            {
                Text = "·  " + signal,
                Foreground = SoftOrMuted(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }

        modules.Children.Clear();
        var visibleModules = profile.Modules
            .Where(m => m.Signal is ModuleUsageSignal.Active or ModuleUsageSignal.PresentEmpty)
            .OrderByDescending(m => m.Signal == ModuleUsageSignal.Active)
            .ThenByDescending(m => m.RowCount)
            .ToList();
        if (visibleModules.Count == 0)
        {
            modules.Children.Add(MutedNote("Sem áreas com tabelas marcadoras."));
        }

        foreach (var mod in visibleModules)
        {
            var active = mod.Signal == ModuleUsageSignal.Active;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var status = new TextBlock
            {
                Text = active ? "Activo" : "Sem movimento",
                Foreground = active ? Ok : Warn,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(status, Dock.Right);
            row.Children.Add(status);
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = mod.Area,
                        Foreground = Text,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 13
                    },
                    new TextBlock
                    {
                        Text = active
                            ? $"{mod.RowCount:N0} linhas · {FormatSize(mod.SizeKb)}"
                            : string.Join(", ", mod.MarkerTables),
                        Foreground = Muted,
                        FontSize = 11,
                        Margin = new Thickness(0, 2, 0, 0)
                    }
                }
            });
            modules.Children.Add(row);
        }

        volumes.Children.Clear();
        if (profile.TopByRows.Count == 0)
        {
            volumes.Children.Add(MutedNote("Sem volumes de negócio para mostrar."));
            return;
        }

        var maxRows = Math.Max(1L, profile.TopByRows.Max(v => v.RowCount));
        foreach (var vol in profile.TopByRows.Take(8))
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var qty = new TextBlock
            {
                Text = vol.RowCount.ToString("N0"),
                Foreground = AccentSoft,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(qty, Dock.Right);
            head.Children.Add(qty);
            head.Children.Add(new TextBlock
            {
                Text = $"{vol.Table}",
                Foreground = Text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            });
            volumes.Children.Add(head);
            volumes.Children.Add(new TextBlock
            {
                Text = $"{vol.Area} · {FormatSize(vol.SizeKb)}",
                Foreground = Muted,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 4)
            });

            var fillHost = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 12) };
            fillHost.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(Math.Max(vol.RowCount, 0.001), GridUnitType.Star)
            });
            fillHost.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(Math.Max(maxRows - vol.RowCount, 0.001), GridUnitType.Star)
            });
            var fill = new Border { Background = Accent, CornerRadius = new CornerRadius(2) };
            Grid.SetColumn(fill, 0);
            fillHost.Children.Add(fill);
            volumes.Children.Add(new Border
            {
                Background = BarTrack,
                CornerRadius = new CornerRadius(2),
                Child = fillHost
            });
        }
    }

    private static Brush SoftOrMuted() => Brush("#B8C4D0");

    private static void RenderJunk(Panel host, TextBlock summary, DatabaseHealthReport health)
    {
        host.Children.Clear();
        if (health.JunkCandidates.Count == 0)
        {
            summary.Text = "Nenhum candidato a lixo detectado com as heurísticas actuais.";
            host.Children.Add(MutedNote("Nada a assinalar."));
            return;
        }

        var parts = new List<string>
        {
            $"{health.JunkCandidates.Count:N0} candidato(s)",
            $"total {FormatSize(health.JunkTotalSizeKb)}"
        };
        if (health.BackupPrefixTableCount > 0)
        {
            parts.Add($"{health.BackupPrefixTableCount:N0} BACKUP% ({FormatSize(health.BackupPrefixTotalSizeKb)})");
        }

        if (health.InstallationDictionaryAvailable)
        {
            parts.Add(
                health.MissingFromInstallationDictionaryCount > 0
                    ? $"{health.MissingFromInstallationDictionaryCount:N0} fora do dbo.dic ({FormatSize(health.MissingFromInstallationDictionarySizeKb)})"
                    : "dbo.dic: todas as tabelas físicas estão no dicionário");
        }
        else
        {
            parts.Add("dbo.dic ainda não cruzado — execute nova recolha");
        }

        summary.Text = string.Join(" · ", parts);

        foreach (var item in health.JunkCandidates.Take(60))
        {
            var isBackup = DatabaseJunkHeuristics.IsBackupPrefixTable(item.Table);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var size = new TextBlock
            {
                Text = FormatSize(item.SizeKb),
                Foreground = isBackup ? Danger : Warn,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            row.Children.Add(new TextBlock
            {
                Text = UiTableNames.Format(item.Schema, item.Table),
                Foreground = Text,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            host.Children.Add(row);
        }

        if (health.JunkCandidates.Count > 60)
        {
            host.Children.Add(MutedNote($"… e mais {health.JunkCandidates.Count - 60} tabelas."));
        }
    }

    private static Brush AlertBrush(ColumnLoadAlertLevel level) => level switch
    {
        ColumnLoadAlertLevel.Critical => Danger,
        ColumnLoadAlertLevel.High => Brush("#FB923C"),
        ColumnLoadAlertLevel.Watch => Warn,
        _ => Ok
    };

    private static string FormatSize(long? sizeKb)
    {
        if (sizeKb is null or < 0)
        {
            return "tamanho n/d";
        }

        if (sizeKb < 1024)
        {
            return $"{sizeKb:N0} KB";
        }

        var mb = sizeKb.Value / 1024.0;
        if (mb < 1024)
        {
            return $"{mb:N1} MB";
        }

        return $"{mb / 1024.0:N2} GB";
    }

    private static void RenderActivityChart(
        Panel host,
        IReadOnlyList<TechnicalObjectRecord> objects,
        Func<string, string> friendlyKind)
    {
        host.Children.Clear();
        var rows = objects
            .Where(o => PersonalizationKinds.Contains(o.Kind))
            .Select(o => (o.Kind, Estado: TryEstado(o.SummaryJson)))
            .Where(x => x.Estado is not null)
            .GroupBy(x => x.Kind)
            .Select(g =>
            {
                var activo = g.Count(x => x.Estado == "Activo");
                var inactivo = g.Count(x => x.Estado == "Inactivo");
                return (Kind: g.Key, Activo: activo, Inactivo: inactivo, Total: activo + inactivo);
            })
            .Where(x => x.Total > 0)
            .OrderByDescending(x => x.Inactivo)
            .ThenByDescending(x => x.Total)
            .ToList();

        if (rows.Count == 0)
        {
            host.Children.Add(MutedNote("Sem metadados de estado nesta recolha."));
            return;
        }

        var totalActivo = rows.Sum(r => r.Activo);
        var totalInactivo = rows.Sum(r => r.Inactivo);
        host.Children.Add(new TextBlock
        {
            Text = $"Total com estado: {totalActivo + totalInactivo:N0}  ·  Activo {totalActivo:N0}  ·  Inactivo {totalInactivo:N0}",
            Foreground = Muted,
            Margin = new Thickness(0, 0, 0, 12),
            FontSize = 12
        });

        foreach (var row in rows)
        {
            var right = new TextBlock
            {
                Text = $"Activo {row.Activo} · Inactivo {row.Inactivo}",
                Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(right, Dock.Right);
            header.Children.Add(right);
            header.Children.Add(new TextBlock
            {
                Text = friendlyKind(row.Kind),
                Foreground = Text,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            host.Children.Add(header);

            var track = new Grid { Height = 12, Margin = new Thickness(0, 0, 0, 12) };
            var a = Math.Max(row.Activo, 0.001);
            var i = Math.Max(row.Inactivo, 0.001);
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(a, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i, GridUnitType.Star) });
            var activeBar = new Border { Background = Ok, CornerRadius = new CornerRadius(4, 0, 0, 4) };
            var inactiveBar = new Border { Background = Danger, CornerRadius = new CornerRadius(0, 4, 4, 0) };
            Grid.SetColumn(activeBar, 0);
            Grid.SetColumn(inactiveBar, 1);
            track.Children.Add(activeBar);
            track.Children.Add(inactiveBar);
            var wrap = new Border { Background = BarTrack, CornerRadius = new CornerRadius(4), Child = track };
            host.Children.Add(wrap);
        }
    }

    private static string? TryEstado(string? summaryJson)
    {
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(summaryJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("estado", out var estado)
                && estado.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrWhiteSpace(estado.GetString()))
            {
                return estado.GetString();
            }

            foreach (var prop in new[] { "inactivo", "inativo" })
            {
                if (!root.TryGetProperty(prop, out var flag))
                {
                    continue;
                }

                var inactive = flag.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.True => true,
                    System.Text.Json.JsonValueKind.False => false,
                    System.Text.Json.JsonValueKind.Number => flag.TryGetInt64(out var n) ? n != 0 : flag.GetDouble() != 0,
                    System.Text.Json.JsonValueKind.String =>
                        flag.GetString() is { } s
                        && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1"),
                    _ => false
                };
                return inactive ? "Inactivo" : "Activo";
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static void RenderBarChart(Panel host, IReadOnlyList<(string Label, int Count)> series, Brush barColor)
    {
        host.Children.Clear();
        if (series.Count == 0)
        {
            host.Children.Add(MutedNote("Sem itens nesta categoria."));
            return;
        }

        var max = Math.Max(1, series.Max(s => s.Count));
        foreach (var (label, count) in series)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

            var name = new TextBlock
            {
                Text = label,
                Foreground = Text,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(name, 0);

            var fillHost = new Grid();
            fillHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(count, 0.001), GridUnitType.Star) });
            fillHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(max - count, 0.001), GridUnitType.Star) });
            var fill = new Border { Background = barColor, CornerRadius = new CornerRadius(4) };
            Grid.SetColumn(fill, 0);
            fillHost.Children.Add(fill);

            var track = new Border
            {
                Background = BarTrack,
                CornerRadius = new CornerRadius(4),
                Height = 14,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = fillHost
            };
            Grid.SetColumn(track, 1);

            var value = new TextBlock
            {
                Text = count.ToString("N0"),
                Foreground = Muted,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                FontWeight = FontWeights.SemiBold
            };
            Grid.SetColumn(value, 2);

            row.Children.Add(name);
            row.Children.Add(track);
            row.Children.Add(value);
            host.Children.Add(row);
        }
    }

    private static UIElement KpiCard(string title, string value, string subtitle, Brush accent)
    {
        var accentBar = new Border
        {
            Width = 4,
            Background = accent,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 12, 0)
        };

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Muted,
            FontSize = 12
        });
        body.Children.Add(new TextBlock
        {
            Text = value,
            Foreground = Text,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 2)
        });
        body.Children.Add(new TextBlock
        {
            Text = subtitle,
            Foreground = Muted,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        });

        var content = new DockPanel();
        DockPanel.SetDock(accentBar, Dock.Left);
        content.Children.Add(accentBar);
        content.Children.Add(body);

        return new Border
        {
            Background = PanelInner,
            BorderBrush = Brush("#2B3542"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 10, 10),
            Child = content
        };
    }

    private static TextBlock MutedNote(string text) => new()
    {
        Text = text,
        Foreground = Muted,
        Margin = new Thickness(0, 8, 0, 0)
    };

    private static (string Text, Brush Fg, Brush Bg) StatusStyle(WorkspaceSummary summary)
    {
        if (summary.ErrorCount > 0)
        {
            return ("Com erros", Danger, Brush("#2A1818"));
        }

        if (summary.WarningCount > 0)
        {
            return ("Com avisos", Warn, Brush("#2A2414"));
        }

        return summary.Status.ToLowerInvariant() switch
        {
            "analyzed" or "succeeded" or "completed" => ("OK", Ok, Brush("#1A2A20")),
            _ => (summary.Status, Accent, Brush("#1A2A38"))
        };
    }

    private static int CountOf(IReadOnlyDictionary<string, int> counts, string kind) =>
        counts.TryGetValue(kind, out var n) ? n : 0;

    private static SolidColorBrush Brush(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        if (b.CanFreeze)
        {
            b.Freeze();
        }

        return b;
    }
}
