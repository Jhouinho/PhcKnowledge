using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Search;
using Microsoft.Win32;
using PhcKnowledgeScanner.Abstractions.Connection;
using PhcKnowledgeScanner.Abstractions.Inventory;
using PhcKnowledgeScanner.Abstractions.Inventory.Knowledge;
using PhcKnowledgeScanner.Abstractions.Progress;
using PhcKnowledgeScanner.Abstractions.SchemaSnapshot;
using PhcKnowledgeScanner.Application.Services;

namespace PhcKnowledgeScanner.Desktop;

public partial class MainWindow : Window
{
    private readonly IConnectionAppService _connectionService;
    private readonly IScanAppService _scanService;
    private readonly IInventoryAppService _inventoryService;
    private readonly IWorkspaceExportService _exportService;
    private readonly IDatabaseSchemaSnapshotService _schemaSnapshotService;
    private readonly WorkspaceSessionHost _workspaceSessionHost;

    private CancellationTokenSource? _scanCts;
    private readonly ObservableCollection<string> _progressLog = [];
    private readonly ObservableCollection<ExplorerGroup> _groups = [];
    private readonly ObservableCollection<InventoryTableListItem> _inventoryTables = [];
    private readonly ObservableCollection<RelationListItem> _outgoingRelations = [];
    private readonly ObservableCollection<RelationListItem> _incomingRelations = [];
    private readonly ObservableCollection<FieldMappingView> _fieldMappings = [];
    private SqlConnectionRequest? _lastRequest;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _inventorySearchDebounce;
    private SearchPanel? _codeSearchPanel;
    private string? _lastListSearch;
    private bool _suppressGroupSelection;
    private bool _suppressInventorySelection;
    private bool _suppressRelationSelection;
    private bool _suppressFieldMappingSelection;
    private string? _selectedInventoryObjectId;
    private RelationDetailView? _selectedRelationDetail;
    private bool _sidebarCollapsed;

    public MainWindow(
        IConnectionAppService connectionService,
        IScanAppService scanService,
        IInventoryAppService inventoryService,
        IWorkspaceExportService exportService,
        IDatabaseSchemaSnapshotService schemaSnapshotService)
    {
        InitializeComponent();
        WindowChromeHelper.ApplyDarkTitleBar(this);
        _connectionService = connectionService;
        _scanService = scanService;
        _inventoryService = inventoryService;
        _exportService = exportService;
        _schemaSnapshotService = schemaSnapshotService;
        _workspaceSessionHost = new WorkspaceSessionHost();

        LstProgressLog.ItemsSource = _progressLog;
        LstObjectGroups.ItemsSource = _groups;
        LstInventoryTables.ItemsSource = _inventoryTables;
        LstOutgoingRelations.ItemsSource = _outgoingRelations;
        LstIncomingRelations.ItemsSource = _incomingRelations;
        LstFieldMappings.ItemsSource = _fieldMappings;
        DarkSyntaxHighlighting.ConfigureEditor(CodeEditor);
        _codeSearchPanel = SearchPanel.Install(CodeEditor);
        DarkSyntaxHighlighting.ConfigureSearchPanel(_codeSearchPanel);

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _searchDebounce.Tick += async (_, _) =>
        {
            _searchDebounce.Stop();
            if (IsLoaded && PageExplorer.Visibility == Visibility.Visible)
            {
                await LoadObjectsAsync();
            }
        };

        _inventorySearchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _inventorySearchDebounce.Tick += (_, _) =>
        {
            _inventorySearchDebounce.Stop();
            if (IsLoaded && PageInventory.Visibility == Visibility.Visible)
            {
                RefreshInventoryTableList();
            }
        };

        Closed += MainWindow_OnClosed;
        UpdateSearchWatermark();
        UpdateInventorySearchWatermark();
        UpdateInventorySessionChrome();
        ShowPage("connection");
    }

    private void BtnSidebarToggle_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

    private void BrandMark_Click(object sender, MouseButtonEventArgs e)
    {
        if (_sidebarCollapsed)
        {
            ToggleSidebar();
        }
    }

    private void ToggleSidebar()
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        ApplySidebarState();
    }

    private void ApplySidebarState()
    {
        var labelVisibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;

        if (_sidebarCollapsed)
        {
            ColSidebar.Width = new GridLength(76);
            SidebarRoot.Padding = new Thickness(10, 16, 10, 16);
            PanelBrandText.Visibility = Visibility.Collapsed;
            TxtNavLabel.Visibility = Visibility.Collapsed;
            PanelEnvCard.Visibility = Visibility.Collapsed;
            BtnSidebarToggle.ToolTip = "Expandir menu";
            BtnSidebarToggle.HorizontalAlignment = HorizontalAlignment.Center;
            BtnSidebarToggle.Margin = new Thickness(0, 0, 0, 12);
            BtnSidebarToggle.Content = CreateToggleIcon(expand: true);
        }
        else
        {
            ColSidebar.Width = new GridLength(248);
            SidebarRoot.Padding = new Thickness(14, 18, 14, 18);
            PanelBrandText.Visibility = Visibility.Visible;
            TxtNavLabel.Visibility = Visibility.Visible;
            PanelEnvCard.Visibility = Visibility.Visible;
            BtnSidebarToggle.ToolTip = "Recolher menu";
            BtnSidebarToggle.HorizontalAlignment = HorizontalAlignment.Right;
            BtnSidebarToggle.Margin = new Thickness(0, 0, 0, 8);
            BtnSidebarToggle.Content = CreateToggleIcon(expand: false);
        }

        foreach (var text in new[]
                 {
                     NavConnectionText, NavProgressText, NavDashboardText, NavInventoryText,
                     NavExplorerText, NavAnalysisText, NavExportText
                 })
        {
            text.Visibility = labelVisibility;
        }

        foreach (var btn in NavButtons())
        {
            btn.HorizontalContentAlignment = _sidebarCollapsed
                ? HorizontalAlignment.Center
                : HorizontalAlignment.Left;
            btn.Padding = _sidebarCollapsed ? new Thickness(8, 8, 8, 8) : new Thickness(10, 8, 12, 8);

            if (btn.Content is StackPanel panel)
            {
                foreach (var child in panel.Children)
                {
                    if (child is Border badge)
                    {
                        badge.Margin = _sidebarCollapsed
                            ? new Thickness(0)
                            : new Thickness(0, 0, 11, 0);
                        badge.HorizontalAlignment = HorizontalAlignment.Center;
                    }
                }
            }
        }
    }

    private System.Windows.Shapes.Path CreateToggleIcon(bool expand)
    {
        var path = new System.Windows.Shapes.Path
        {
            Style = (Style)FindResource("NavIconGlowViolet"),
            Data = (System.Windows.Media.Geometry)FindResource(expand ? "IconExpand" : "IconCollapse")
        };
        return path;
    }

    private IEnumerable<Button> NavButtons() =>
    [
        NavConnection, NavProgress, NavDashboard, NavInventory, NavExplorer, NavAnalysis, NavExport
    ];

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            ShowPage(tag);
            if (tag is "dashboard" or "explorer" or "analysis")
            {
                _ = RefreshViewsAsync();
            }
        }
    }

    private void ShowPage(string tag)
    {
        PageConnection.Visibility = tag == "connection" ? Visibility.Visible : Visibility.Collapsed;
        PageProgress.Visibility = tag == "progress" ? Visibility.Visible : Visibility.Collapsed;
        PageDashboard.Visibility = tag == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        PageInventory.Visibility = tag == "inventory" ? Visibility.Visible : Visibility.Collapsed;
        PageExplorer.Visibility = tag == "explorer" ? Visibility.Visible : Visibility.Collapsed;
        PageAnalysis.Visibility = tag == "analysis" ? Visibility.Visible : Visibility.Collapsed;
        PageExport.Visibility = tag == "export" ? Visibility.Visible : Visibility.Collapsed;
        SetNavSelected(tag);
        if (tag == "inventory")
        {
            _ = EnsureInventoryAttachedAsync();
        }
    }

    /// <summary>
    /// Após recolha (ou ao abrir Inventário), anexa o <c>workspace-current</c> à sessão de inventário.
    /// </summary>
    private async Task EnsureInventoryAttachedAsync()
    {
        if (_workspaceSessionHost.HasSession)
        {
            RefreshInventoryTableList();
            return;
        }

        var workspaceRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PhcKnowledgeScanner",
            "workspace-current");
        if (!File.Exists(Path.Combine(workspaceRoot, "workspace.db")))
        {
            RefreshInventoryTableList();
            return;
        }

        await AttachInventoryWorkspaceAsync(workspaceRoot);
    }

    private async Task AttachInventoryWorkspaceAsync(string workspaceRoot)
    {
        if (_workspaceSessionHost.IsOpening)
        {
            return;
        }

        var dbPath = Path.Combine(workspaceRoot, "workspace.db");
        if (!File.Exists(dbPath))
        {
            AppendLog($"Inventário: workspace.db não encontrado em {workspaceRoot}.");
            return;
        }

        TxtInventorySessionTitle.Text = "A carregar inventário da recolha…";
        TxtInventorySessionMeta.Text = dbPath;

        WorkspaceSessionOpenResult result;
        try
        {
            result = await _workspaceSessionHost.OpenAsync(workspaceRoot);
        }
        catch (Exception ex)
        {
            result = WorkspaceSessionOpenResult.Failed(ex.Message);
        }

        if (!result.Success)
        {
            AppendLog("Inventário: " + (result.ErrorMessage ?? "falha ao anexar a recolha actual."));
            UpdateInventorySessionChrome();
            return;
        }

        ClearInventoryDetail();
        UpdateInventorySessionChrome();
        RefreshInventoryTableList();
        AppendLog($"Inventário: {result.Session!.Tables.Count} tabelas carregadas da recolha actual.");
    }

    private void SetNavSelected(string tag)
    {
        var selected = (Style)FindResource("NavButtonSelected");
        var normal = (Style)FindResource("NavButton");
        foreach (var btn in NavButtons())
        {
            btn.Style = string.Equals(btn.Tag as string, tag, StringComparison.OrdinalIgnoreCase)
                ? selected
                : normal;
        }

        // O estilo repõe padding/alinhamento; reaplicar estado recolhido se necessário.
        if (_sidebarCollapsed)
        {
            ApplySidebarState();
        }
    }

    private void CmbAuth_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Durante InitializeComponent o ComboBox dispara SelectionChanged antes dos outros controlos existirem.
        if (LblUser is null || TxtUser is null || LblPassword is null || TxtPassword is null)
        {
            return;
        }

        var sqlAuth = GetSelectedAuth() == SqlAuthenticationMode.SqlPassword;
        LblUser.Visibility = sqlAuth ? Visibility.Visible : Visibility.Collapsed;
        TxtUser.Visibility = sqlAuth ? Visibility.Visible : Visibility.Collapsed;
        LblPassword.Visibility = sqlAuth ? Visibility.Visible : Visibility.Collapsed;
        TxtPassword.Visibility = sqlAuth ? Visibility.Visible : Visibility.Collapsed;
    }

    private SqlAuthenticationMode GetSelectedAuth()
    {
        if (CmbAuth.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<SqlAuthenticationMode>(tag, out var mode))
        {
            return mode;
        }

        return SqlAuthenticationMode.Windows;
    }

    private SqlConnectionRequest BuildRequest()
    {
        return new SqlConnectionRequest
        {
            Server = TxtServer.Text.Trim(),
            Database = TxtDatabase.Text.Trim(),
            AuthenticationMode = GetSelectedAuth(),
            UserName = string.IsNullOrWhiteSpace(TxtUser.Text) ? null : TxtUser.Text.Trim(),
            Password = TxtPassword.Password.Length == 0 ? null : TxtPassword.Password,
            TrustServerCertificate = true
        };
    }

    private async void BtnTestConnection_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            TxtConnectionStatus.Text = "A testar ligação...";
            var result = await _connectionService.TestConnectionAsync(BuildRequest());
            TxtConnectionStatus.Text = result.Succeeded
                ? $"{result.Message}\nServidor: {result.ServerVersion}\nBD: {result.DatabaseName}\nUtilizador: {result.CurrentUser}"
                : result.Message;
            TxtConnectionStatus.Foreground = result.Succeeded
                ? (System.Windows.Media.Brush)FindResource("OkBrush")
                : (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
        catch (Exception ex)
        {
            TxtConnectionStatus.Text = ex.Message;
            TxtConnectionStatus.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
    }

    private async void BtnStartScan_Click(object sender, RoutedEventArgs e)
    {
        _lastRequest = BuildRequest();
        if (string.IsNullOrWhiteSpace(_lastRequest.Database))
        {
            MessageBox.Show("Indique a base de dados.", "Ligação", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        _progressLog.Clear();
        ShowPage("progress");
        ProgressBarScan.Value = 0;

        var workspaceRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PhcKnowledgeScanner",
            "workspace-current");

        var sink = new UiProgressSink(this);
        try
        {
            TxtConnectionStatus.Text = "Recolha em curso...";
            var manifest = await Task.Run(
                () => _scanService.RunStructureScanAsync(_lastRequest, workspaceRoot, sink, _scanCts.Token),
                _scanCts.Token);

            AppendLog($"Concluído. Collectors: {manifest.Results.Count}. Versão scanner: {manifest.ScannerVersion}");
            await AttachInventoryWorkspaceAsync(workspaceRoot);
            await RefreshViewsAsync();
            ShowPage("dashboard");
            TxtConnectionStatus.Text = "Recolha concluída.";
            TxtConnectionStatus.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
        }
        catch (OperationCanceledException)
        {
            AppendLog("Recolha cancelada.");
            TxtProgressStage.Text = "Cancelada";
        }
        catch (Exception ex)
        {
            AppendLog("Erro: " + ex.Message);
            MessageBox.Show(ex.Message, "Recolha", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            // Limpar password da UI após uso opcional? Mantemos na sessão para re-scan; não persistimos.
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => _scanCts?.Cancel();

    private async void BtnOpenWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (_workspaceSessionHost.IsOpening)
        {
            MessageBox.Show(
                "Já existe uma abertura de workspace em curso.",
                "Inventário",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Abrir workspace SQLite",
            Filter = "Workspace SQLite (workspace.db)|workspace.db|Ficheiros SQLite (*.db)|*.db|Todos (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        TxtInventorySessionTitle.Text = "A abrir workspace…";
        TxtInventorySessionMeta.Text = dialog.FileName;
        TxtInventorySearch.IsEnabled = false;

        var previousScanId = _workspaceSessionHost.ActiveSession?.ScanId;
        WorkspaceSessionOpenResult result;
        try
        {
            result = await _workspaceSessionHost.OpenAsync(dialog.FileName);
        }
        catch (Exception ex)
        {
            result = WorkspaceSessionOpenResult.Failed(ex.Message);
        }

        if (!result.Success || result.Session is null)
        {
            UpdateInventorySessionChrome();
            MessageBox.Show(
                result.ErrorMessage ?? "Falha ao abrir o workspace.",
                "Inventário",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            // Sessão anterior preservada pelo host — repor lista se ainda válida.
            if (_workspaceSessionHost.HasSession
                && string.Equals(previousScanId, _workspaceSessionHost.ActiveSession?.ScanId, StringComparison.Ordinal))
            {
                RefreshInventoryTableList();
            }

            return;
        }

        ClearInventoryDetail();
        UpdateInventorySessionChrome();
        RefreshInventoryTableList();
        ShowPage("inventory");
    }

    private async void BtnCloseWorkspaceSession_Click(object sender, RoutedEventArgs e)
    {
        if (!_workspaceSessionHost.HasSession && !_workspaceSessionHost.IsOpening)
        {
            return;
        }

        try
        {
            await _workspaceSessionHost.CloseSessionAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Não foi possível fechar a sessão: " + ex.Message,
                "Inventário",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _inventoryTables.Clear();
        ClearInventoryDetail();
        UpdateInventorySessionChrome();
        TxtInventoryResultCount.Text = string.Empty;
    }

    private void BtnNavigateRelatedFrom_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRelationDetail is { CanNavigateFrom: true, FromObjectId: { } id })
        {
            NavigateToInventoryTable(id);
        }
    }

    private void BtnNavigateRelatedTo_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRelationDetail is { CanNavigateTo: true, ToObjectId: { } id })
        {
            NavigateToInventoryTable(id);
        }
    }

    private void TxtInventorySearch_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateInventorySearchWatermark();
        _inventorySearchDebounce.Stop();
        _inventorySearchDebounce.Start();
    }

    private void TxtInventorySearch_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            TxtInventorySearch.Text = string.Empty;
            RefreshInventoryTableList();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            _inventorySearchDebounce.Stop();
            RefreshInventoryTableList();
            e.Handled = true;
        }
    }

    private void UpdateInventorySearchWatermark()
    {
        if (TxtInventorySearchWatermark is null || TxtInventorySearch is null)
        {
            return;
        }

        TxtInventorySearchWatermark.Visibility = string.IsNullOrWhiteSpace(TxtInventorySearch.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateInventorySessionChrome()
    {
        var session = _workspaceSessionHost.ActiveSession;
        var has = session is not null;
        TxtInventorySearch.IsEnabled = has;
        if (!has)
        {
            TxtInventorySessionTitle.Text = "Nenhum workspace aberto";
            TxtInventorySessionMeta.Text = "Seleccione a pasta do scan ou o ficheiro workspace.db.";
            return;
        }

        var folderName = Path.GetFileName(session!.WorkspaceRootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        TxtInventorySessionTitle.Text = string.IsNullOrWhiteSpace(folderName)
            ? session.InstallationLabel
            : $"{folderName} · {session.InstallationLabel}";
        TxtInventorySessionMeta.Text =
            $"ScanId: {session.ScanId} · {session.Tables.Count} tabelas · {session.DatabasePath}";
    }

    private void RefreshInventoryTableList(string? preferSelectObjectId = null)
    {
        var keepId = preferSelectObjectId ?? _selectedInventoryObjectId;
        _inventoryTables.Clear();
        ClearInventoryRelationPanels();

        if (!_workspaceSessionHost.HasSession)
        {
            TxtInventoryResultCount.Text = string.Empty;
            ClearInventoryTableHeader();
            return;
        }

        var search = string.IsNullOrWhiteSpace(TxtInventorySearch.Text)
            ? null
            : TxtInventorySearch.Text.Trim();
        IReadOnlyList<TechnicalObjectRecord> tables;
        try
        {
            // Ordem já vem priorizada por TableSearch (exact → prefix → contains → schema).
            tables = _workspaceSessionHost.FindTables(search);
        }
        catch (Exception ex)
        {
            TxtInventoryResultCount.Text = ex.Message;
            return;
        }

        foreach (var t in tables)
        {
            _inventoryTables.Add(new InventoryTableListItem(t.ObjectId, UiTableNames.Format(t.SchemaName, t.Name)));
        }

        TxtInventoryResultCount.Text = $"{tables.Count} tabelas";

        if (!string.IsNullOrWhiteSpace(keepId)
            && _inventoryTables.Any(t => string.Equals(t.ObjectId, keepId, StringComparison.OrdinalIgnoreCase)))
        {
            SelectInventoryTableInList(keepId);
            ShowInventoryTable(keepId);
        }
        else
        {
            _selectedInventoryObjectId = null;
            ClearInventoryTableHeader();
            ClearInventoryRelationPanels();
        }
    }

    private void InventoryTable_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressInventorySelection)
        {
            return;
        }

        if (LstInventoryTables.SelectedItem is not InventoryTableListItem item)
        {
            _selectedInventoryObjectId = null;
            ClearInventoryRelationPanels();
            ClearInventoryTableHeader();
            return;
        }

        ShowInventoryTable(item.ObjectId);
    }

    private void InventoryRelation_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRelationSelection)
        {
            return;
        }

        if (sender is not ListBox list)
        {
            return;
        }

        if (list.SelectedItem is not RelationListItem item)
        {
            if (ReferenceEquals(list, LstOutgoingRelations) || ReferenceEquals(list, LstIncomingRelations))
            {
                // Só limpar detalhe se nenhuma lista tiver selecção.
                if (LstOutgoingRelations.SelectedItem is null && LstIncomingRelations.SelectedItem is null)
                {
                    ClearRelationDetail();
                }
            }

            return;
        }

        // Evitar selecção simultânea nas duas listas.
        _suppressRelationSelection = true;
        try
        {
            if (ReferenceEquals(list, LstOutgoingRelations))
            {
                LstIncomingRelations.SelectedItem = null;
            }
            else
            {
                LstOutgoingRelations.SelectedItem = null;
            }
        }
        finally
        {
            _suppressRelationSelection = false;
        }

        ShowRelationDetail(item.KnowledgeRelationId);
    }

    private void ShowInventoryTable(string objectId)
    {
        var table = _workspaceSessionHost.GetTable(objectId);
        if (table is null)
        {
            ClearInventoryDetail();
            return;
        }

        _selectedInventoryObjectId = objectId;
        TxtInventoryDetailTitle.Text = UiTableNames.Format(table.SchemaName, table.Name);

        TxtInventoryDetailBody.Text = FormatInventoryTableSummary(table);

        LoadRelationsForSelectedTable(objectId);
    }

    private static string FormatInventoryTableSummary(TechnicalObjectRecord table)
    {
        var parts = new List<string>();
        long? rows = null;
        long? sizeKb = null;
        int? cols = null;
        int? userFields = null;

        if (!string.IsNullOrWhiteSpace(table.SummaryJson))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(table.SummaryJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("rowCount", out var r) && r.TryGetInt64(out var rv))
                {
                    rows = rv;
                }

                if (root.TryGetProperty("sizeKb", out var s) && s.TryGetInt64(out var sv))
                {
                    sizeKb = sv;
                }

                if (root.TryGetProperty("columnCount", out var c) && c.TryGetInt32(out var cv))
                {
                    cols = cv;
                }

                if (root.TryGetProperty("userFieldCount", out var u) && u.TryGetInt32(out var uv))
                {
                    userFields = uv;
                }
            }
            catch
            {
                // ignore
            }
        }

        if (rows is not null)
        {
            parts.Add($"{rows.Value:N0} linhas");
        }

        if (sizeKb is not null)
        {
            parts.Add(sizeKb.Value < 1024
                ? $"{sizeKb.Value:N0} KB"
                : $"{sizeKb.Value / 1024.0:0.#} MB");
        }

        if (cols is not null)
        {
            parts.Add($"{cols.Value:N0} colunas");
        }

        if (userFields is > 0)
        {
            parts.Add($"{userFields.Value:N0} campos u_*");
        }

        parts.Add($"recolhido {table.CollectedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}");
        return string.Join("  ·  ", parts);
    }

    private void LoadRelationsForSelectedTable(string objectId)
    {
        _outgoingRelations.Clear();
        _incomingRelations.Clear();
        ClearRelationDetail();

        var session = _workspaceSessionHost.ActiveSession;
        if (session is null)
        {
            TxtInventoryRelationSummary.Text = string.Empty;
            TxtOutgoingCount.Text = string.Empty;
            TxtIncomingCount.Text = string.Empty;
            return;
        }

        // Mesma projeção em memória — ProjectionBuildCount não muda.
        var board = InventoryRelationExplorer.BuildBoard(session.Knowledge, objectId);
        foreach (var item in board.Outgoing)
        {
            _outgoingRelations.Add(item);
        }

        foreach (var item in board.Incoming)
        {
            _incomingRelations.Add(item);
        }

        TxtOutgoingCount.Text = $"{board.Outgoing.Count} relações de saída";
        TxtIncomingCount.Text = $"{board.Incoming.Count} relações de entrada";
        TxtInventoryRelationSummary.Text =
            board.Outgoing.Count + board.Incoming.Count == 0
                ? "Sem relações declaradas ou derivadas para esta tabela."
                : $"{board.Outgoing.Count} de saída  ·  {board.Incoming.Count} de entrada";
    }

    private void ShowRelationDetail(string knowledgeRelationId)
    {
        var session = _workspaceSessionHost.ActiveSession;
        if (session is null)
        {
            ClearRelationDetail();
            return;
        }

        var detail = InventoryRelationExplorer.BuildDetail(session.Knowledge, knowledgeRelationId);
        _selectedRelationDetail = detail;
        if (detail is null)
        {
            TxtRelationDetailBody.Text = "Relação não encontrada na projeção.";
            BtnNavigateRelatedFrom.IsEnabled = false;
            BtnNavigateRelatedTo.IsEnabled = false;
            ClearFieldMappingsPanel();
            return;
        }

        BtnNavigateRelatedFrom.IsEnabled = detail.CanNavigateFrom;
        BtnNavigateRelatedTo.IsEnabled = detail.CanNavigateTo;
        TxtRelationDetailBody.Text = FormatRelationDetail(detail);
        LoadFieldMappings(detail.FieldMappings);
    }

    private void LoadFieldMappings(IReadOnlyList<FieldMappingView> mappings)
    {
        _suppressFieldMappingSelection = true;
        try
        {
            _fieldMappings.Clear();
            foreach (var m in mappings)
            {
                _fieldMappings.Add(m);
            }

            if (LstFieldMappings is not null)
            {
                LstFieldMappings.SelectedItem = null;
            }
        }
        finally
        {
            _suppressFieldMappingSelection = false;
        }

        if (TxtFieldMappingCount is not null)
        {
            TxtFieldMappingCount.Text = mappings.Count == 0
                ? "0 mapeamentos"
                : $"{mappings.Count} mapeamentos";
        }

        if (TxtFieldMappingDetailBody is not null)
        {
            TxtFieldMappingDetailBody.Text = mappings.Count == 0
                ? "Esta relação não tem FieldMappings na projeção."
                : "Seleccione um mapeamento.";
        }
    }

    private void FieldMapping_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFieldMappingSelection)
        {
            return;
        }

        if (LstFieldMappings.SelectedItem is not FieldMappingView mapping)
        {
            if (TxtFieldMappingDetailBody is not null)
            {
                TxtFieldMappingDetailBody.Text = _fieldMappings.Count == 0
                    ? "Esta relação não tem FieldMappings na projeção."
                    : "Seleccione um mapeamento.";
            }

            return;
        }

        if (TxtFieldMappingDetailBody is not null)
        {
            TxtFieldMappingDetailBody.Text = FormatFieldMappingDetail(mapping);
        }
    }

    private static string FormatFieldMappingDetail(FieldMappingView m)
    {
        var lines = new List<string>
        {
            $"FieldMappingId: {m.FieldMappingId}",
            $"Tipo: {m.Kind} — {m.KindLabel}",
            $"Operador: {m.Operator}",
            $"PredicateText: {m.PredicateText}",
            $"Contexto lógico: {m.LogicalContextLabel}",
            $"LogicalPath: {m.LogicalPath}",
            $"AstPath: {m.AstPath}",
            $"PredicateOrdinal: {m.PredicateOrdinal}",
            string.Empty,
            "— Lado esquerdo —",
        };
        lines.AddRange(FormatOperandLines(m.Left));
        lines.Add(string.Empty);
        lines.Add("— Lado direito —");
        lines.AddRange(FormatOperandLines(m.Right));
        lines.Add(string.Empty);
        lines.Add("— Proveniência —");
        lines.Add($"EvidenceId: {m.EvidenceId}");
        lines.Add($"Evidência: {m.EvidenceKindLabel}" +
                  (m.EvidenceKind is null ? string.Empty : $" ({m.EvidenceKind})"));
        lines.Add($"InterpretationEvidenceId: {m.InterpretationEvidenceId ?? "(n/d)"}");
        lines.Add($"ParserVersion: {m.ParserVersion ?? "(n/d)"}");
        if (!string.IsNullOrWhiteSpace(m.DiagnosticsJson))
        {
            lines.Add($"DiagnosticsJson: {m.DiagnosticsJson}");
        }
        else
        {
            lines.Add("Diagnósticos: (nenhum)");
        }

        if (m.HasIncompleteResolution)
        {
            lines.Add("Estado: resolução incompleta (campo não resolvido / ambíguo / não qualificado presente)");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static IEnumerable<string> FormatOperandLines(FieldOperandView op)
    {
        yield return $"  Tipo operando: {op.KindLabel} ({op.Kind})";
        yield return $"  Texto original: {(string.IsNullOrWhiteSpace(op.OriginalText) ? "(Não especificado)" : op.OriginalText)}";
        if (op.PrimaryField is not null)
        {
            yield return $"  Campo: {FormatMappedFieldLines(op.PrimaryField)}";
        }
        else
        {
            yield return "  Campo principal: (Não especificado)";
        }

        if (op.ContainedFields.Count > 0)
        {
            yield return "  Campos contidos na expressão:";
            foreach (var f in op.ContainedFields)
            {
                yield return "    · " + FormatMappedFieldLines(f);
            }
        }
    }

    private static string FormatMappedFieldLines(MappedFieldView f) =>
        $"{f.Display} · tabela={f.TableLabel} · objectId={f.TableObjectId ?? "(n/d)"} · original={f.OriginalText}";

    private static string FormatRelationDetail(RelationDetailView d)
    {
        var from = UiTableNames.StripDefaultSchema(d.FromDisplay);
        var to = UiTableNames.StripDefaultSchema(d.ToDisplay);
        var lines = new List<string>
        {
            $"{from}  →  {to}",
            $"Correspondência: {d.CorrespondenceLabel}",
            $"Fundamento: {d.BasisLabel}",
            $"Evidências: {d.EvidenceKindsLabel}",
            $"Mapeamentos de campos: {d.FieldMappings.Count}"
        };

        if (d.DiagnosticsLines.Count > 0)
        {
            lines.Add("Diagnósticos: " + string.Join("; ", d.DiagnosticsLines.Take(3)));
        }

        foreach (var ev in d.LinkEvidences.Take(3))
        {
            lines.Add($"{ev.KindLabel}: {UiTableNames.StripDefaultSchema(ev.FromDisplay)} → {UiTableNames.StripDefaultSchema(ev.ToDisplay)}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static IEnumerable<string> FormatEvidenceLines(EvidenceView ev)
    {
        yield return $"[{ev.KindLabel}] {ev.EvidenceId}";
        yield return $"  SourceId: {ev.SourceId}";
        yield return $"  De: {ev.FromDisplay} [{ev.FromResolution}] {ev.FromObjectId ?? "(n/d)"}";
        yield return $"  Para: {ev.ToDisplay} [{ev.ToResolution}] {ev.ToObjectId ?? "(n/d)"}";

        if (ev.Kind is RelationEvidenceKind.PhcRel or RelationEvidenceKind.PhcDtl)
        {
            yield return $"  Expressão original: {ev.OriginalExpression ?? "(n/d)"}";
            if (ev.CorrespondenceKind is not null)
            {
                yield return $"  CorrespondenceKind: {ev.CorrespondenceKind}";
            }

            if (!string.IsNullOrWhiteSpace(ev.CorrespondenceGroupId))
            {
                yield return $"  CorrespondenceGroupId: {ev.CorrespondenceGroupId}";
            }
        }
        else if (ev.Kind == RelationEvidenceKind.SqlForeignKey)
        {
            if (!string.IsNullOrWhiteSpace(ev.FkColumnsSummary))
            {
                yield return $"  Colunas: {ev.FkColumnsSummary}";
            }

            if (!string.IsNullOrWhiteSpace(ev.FkActions.DeleteAction))
            {
                yield return $"  DeleteAction: {ev.FkActions.DeleteAction}";
            }

            if (!string.IsNullOrWhiteSpace(ev.FkActions.UpdateAction))
            {
                yield return $"  UpdateAction: {ev.FkActions.UpdateAction}";
            }
        }
        else if (ev.Kind == RelationEvidenceKind.ExpressionInterpretation)
        {
            yield return $"  ParserVersion: {ev.ParserVersion ?? "(n/d)"}";
            yield return $"  ParseStatus: {ev.ParseStatus?.ToString() ?? "(n/d)"}";
            yield return $"  Confidence: {ev.Confidence?.ToString() ?? "(n/d)"}";
            yield return $"  LinkedDeclaredRelationId: {ev.LinkedDeclaredRelationId ?? "(n/d)"}";
            if (!string.IsNullOrWhiteSpace(ev.DiagnosticsJson))
            {
                yield return $"  DiagnosticsJson: {ev.DiagnosticsJson}";
            }
        }

        if (ev.ObservedAtUtc is not null)
        {
            yield return $"  ObservedAtUtc: {ev.ObservedAtUtc:O}";
        }
    }

    private void NavigateToInventoryTable(string objectId)
    {
        if (!_workspaceSessionHost.HasSession)
        {
            return;
        }

        var table = _workspaceSessionHost.GetTable(objectId);
        if (table is null)
        {
            MessageBox.Show(
                "A tabela relacionada não está resolvida no inventário.",
                "Inventário",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        // Garantir visibilidade na lista (limpa filtro se necessário).
        if (_inventoryTables.All(t => !string.Equals(t.ObjectId, objectId, StringComparison.OrdinalIgnoreCase)))
        {
            TxtInventorySearch.Text = table.Name;
            RefreshInventoryTableList(objectId);
            return;
        }

        SelectInventoryTableInList(objectId);
        ShowInventoryTable(objectId);
    }

    private void SelectInventoryTableInList(string objectId)
    {
        var item = _inventoryTables.FirstOrDefault(t =>
            string.Equals(t.ObjectId, objectId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return;
        }

        _suppressInventorySelection = true;
        try
        {
            LstInventoryTables.SelectedItem = item;
            LstInventoryTables.ScrollIntoView(item);
        }
        finally
        {
            _suppressInventorySelection = false;
        }
    }

    private void ClearInventoryDetail()
    {
        _selectedInventoryObjectId = null;
        ClearInventoryTableHeader();
        ClearInventoryRelationPanels();

        if (LstInventoryTables is null)
        {
            return;
        }

        _suppressInventorySelection = true;
        try
        {
            LstInventoryTables.SelectedItem = null;
        }
        finally
        {
            _suppressInventorySelection = false;
        }
    }

    private void ClearInventoryTableHeader()
    {
        if (TxtInventoryDetailTitle is null)
        {
            return;
        }

        TxtInventoryDetailTitle.Text = "Seleccione uma tabela";
        TxtInventoryDetailBody.Text = string.Empty;
        if (TxtInventoryRelationSummary is not null)
        {
            TxtInventoryRelationSummary.Text = string.Empty;
        }
    }

    private void ClearInventoryRelationPanels()
    {
        _outgoingRelations.Clear();
        _incomingRelations.Clear();
        if (TxtOutgoingCount is not null)
        {
            TxtOutgoingCount.Text = string.Empty;
        }

        if (TxtIncomingCount is not null)
        {
            TxtIncomingCount.Text = string.Empty;
        }

        ClearRelationDetail();
    }

    private void ClearRelationDetail()
    {
        _selectedRelationDetail = null;
        if (TxtRelationDetailBody is not null)
        {
            TxtRelationDetailBody.Text = "Seleccione uma relação de saída ou de entrada.";
        }

        if (BtnNavigateRelatedFrom is not null)
        {
            BtnNavigateRelatedFrom.IsEnabled = false;
        }

        if (BtnNavigateRelatedTo is not null)
        {
            BtnNavigateRelatedTo.IsEnabled = false;
        }

        ClearFieldMappingsPanel();

        _suppressRelationSelection = true;
        try
        {
            if (LstOutgoingRelations is not null)
            {
                LstOutgoingRelations.SelectedItem = null;
            }

            if (LstIncomingRelations is not null)
            {
                LstIncomingRelations.SelectedItem = null;
            }
        }
        finally
        {
            _suppressRelationSelection = false;
        }
    }

    private void ClearFieldMappingsPanel()
    {
        _suppressFieldMappingSelection = true;
        try
        {
            _fieldMappings.Clear();
            if (LstFieldMappings is not null)
            {
                LstFieldMappings.SelectedItem = null;
            }
        }
        finally
        {
            _suppressFieldMappingSelection = false;
        }

        if (TxtFieldMappingCount is not null)
        {
            TxtFieldMappingCount.Text = string.Empty;
        }

        if (TxtFieldMappingDetailBody is not null)
        {
            TxtFieldMappingDetailBody.Text = "Seleccione um mapeamento.";
        }
    }

    private async void MainWindow_OnClosed(object? sender, EventArgs e)
    {
        try
        {
            await _workspaceSessionHost.DisposeAsync();
        }
        catch
        {
            // fecho best-effort
        }
    }

    private async void BtnSearch_Click(object sender, RoutedEventArgs e) => await LoadObjectsAsync();

    private async void BtnClearSearch_Click(object sender, RoutedEventArgs e)
    {
        TxtSearch.Text = string.Empty;
        _lastListSearch = null;
        if (TxtFindStatus is not null)
        {
            TxtFindStatus.Text = string.Empty;
        }

        await LoadObjectsAsync();
    }

    private void BtnFindInCode_Click(object sender, RoutedEventArgs e) => OpenCodeSearch();

    private void OpenCodeSearch()
    {
        if (_codeSearchPanel is null)
        {
            return;
        }

        var seed = !string.IsNullOrWhiteSpace(TxtSearch.Text)
            ? TxtSearch.Text.Trim()
            : _lastListSearch;
        if (!string.IsNullOrWhiteSpace(seed))
        {
            _codeSearchPanel.SearchPattern = seed;
        }

        _codeSearchPanel.Open();
        _codeSearchPanel.Reactivate();
    }

    private void TxtSearch_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSearchWatermark();
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private async void TxtSearch_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _searchDebounce.Stop();
            e.Handled = true;
            await LoadObjectsAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            TxtSearch.Text = string.Empty;
            _lastListSearch = null;
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = string.Empty;
            }

            await LoadObjectsAsync();
        }
    }

    private void UpdateSearchWatermark()
    {
        if (TxtSearchWatermark is null || TxtSearch is null)
        {
            return;
        }

        TxtSearchWatermark.Visibility = string.IsNullOrWhiteSpace(TxtSearch.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void ExplorerFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            await LoadObjectsAsync();
        }
    }

    private async void GroupedObject_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressGroupSelection)
        {
            return;
        }

        if (sender is not ListBox list || list.SelectedItem is not ObjectListItem item)
        {
            return;
        }

        // Uma selecção de cada vez entre categorias.
        _suppressGroupSelection = true;
        try
        {
            ClearSiblingListSelections(list);
            await ShowObjectAsync(item.ObjectId);
        }
        finally
        {
            _suppressGroupSelection = false;
        }
    }

    private void ClearSiblingListSelections(ListBox keep)
    {
        foreach (var other in FindVisualChildren<ListBox>(LstObjectGroups))
        {
            if (!ReferenceEquals(other, keep) && other.SelectedItem is not null)
            {
                other.SelectedItem = null;
            }
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is null)
        {
            yield break;
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindVisualChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    private async Task ShowObjectAsync(string objectId)
    {
        var obj = await _inventoryService.GetObjectAsync(objectId);
        if (obj is null)
        {
            return;
        }

        var estado = TryReadEstado(obj.SummaryJson);
        var titleCore = FormatObjectTitleCore(obj);
        TxtObjectTitle.Text = estado is null
            ? $"{FriendlyKind(obj.Kind)} · {titleCore}"
            : $"{FriendlyKind(obj.Kind)} · {titleCore} · {estado}";
        var metaParts = new List<string>();
        if (TryReadSummaryString(obj.SummaryJson, "ecrannm") is { } ecrannm)
        {
            metaParts.Add(ecrannm);
        }

        if (TryReadSummaryString(obj.SummaryJson, "tabela") is { } tabelaMeta)
        {
            metaParts.Add($"Tabela {tabelaMeta}");
        }

        if (TryReadSummaryString(obj.SummaryJson, "grupo") is { } grupoMeta)
        {
            metaParts.Add($"Grupo {grupoMeta}");
        }

        if (TryReadSummaryString(obj.SummaryJson, "sysnmpdu") is { } sysnmpdu)
        {
            metaParts.Add(sysnmpdu);
        }

        if (TryReadSummaryInt(obj.SummaryJson, "pageCount") is { } pageCount)
        {
            metaParts.Add($"{pageCount} página(s)");
        }

        if (TryReadSummaryInt(obj.SummaryJson, "formcCount") is { } formcCount)
        {
            metaParts.Add($"{formcCount} objecto(s) formc");
        }

        if (TryReadSummaryString(obj.SummaryJson, "parentTitle") is { } parentTitle)
        {
            metaParts.Add(parentTitle);
        }
        else if (TryReadSummaryString(obj.SummaryJson, "parentDescricao") is { } parentDesc)
        {
            metaParts.Add(parentDesc);
        }

        TxtObjectMeta.Text = metaParts.Count == 0
            ? obj.ObjectId
            : string.Join("  ·  ", metaParts);

        string? text;
        if (!string.IsNullOrWhiteSpace(obj.DefinitionArtifactId))
        {
            text = await _inventoryService.GetArtifactTextAsync(obj.DefinitionArtifactId);
            text = FormatDefinitionForDisplay(obj.Kind, text, obj.Name);
        }
        else
        {
            text = FormatDefinitionForDisplay(obj.Kind, obj.SummaryJson, obj.Name)
                   ?? "(sem definição SQL / apenas metadados)";
        }

        if (string.Equals(obj.Kind, "phc.custom_screen", StringComparison.OrdinalIgnoreCase)
            && text is not null
            && !text.Contains("Objectos da personalização (dbo.formc)", StringComparison.Ordinal))
        {
            text = await AppendLinkedFormcChildrenAsync(obj.ObjectId, text);
        }

        CodeEditor.Text = text ?? string.Empty;
        DarkSyntaxHighlighting.SetLanguage(CodeEditor, obj.Kind, text);
        JumpToSearchInCode(text);
    }

    private void ClearObjectDetail()
    {
        TxtObjectTitle.Text = "Seleccione uma categoria e depois um objecto";
        TxtObjectMeta.Text = string.Empty;
        if (TxtFindStatus is not null)
        {
            TxtFindStatus.Text = string.Empty;
        }

        CodeEditor.Text = string.Empty;
    }

    private void JumpToSearchInCode(string? text)
    {
        if (TxtFindStatus is not null)
        {
            TxtFindStatus.Text = string.Empty;
        }

        var term = !string.IsNullOrWhiteSpace(TxtSearch.Text) ? TxtSearch.Text.Trim() : _lastListSearch;
        if (string.IsNullOrWhiteSpace(term) || string.IsNullOrEmpty(text))
        {
            return;
        }

        var idx = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = $"“{term}” não encontrado no código";
            }

            return;
        }

        CodeEditor.Select(idx, term.Length);
        CodeEditor.ScrollToLine(CodeEditor.Document.GetLineByOffset(idx).LineNumber);
        if (TxtFindStatus is not null)
        {
            var count = 0;
            var pos = 0;
            while ((pos = text.IndexOf(term, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                pos += term.Length;
            }

            TxtFindStatus.Text = count == 1
                ? $"1 ocorrência de “{term}”"
                : $"{count} ocorrências de “{term}” · Ctrl+F para navegar";
        }
    }

    private void BtnCopyAll_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(CodeEditor.Text))
        {
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = "Nada para copiar.";
            }

            return;
        }

        CodeEditor.SelectAll();
        CodeEditor.TextArea.Focus();
        if (DarkSyntaxHighlighting.TrySetClipboard(CodeEditor.Text))
        {
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = $"Copiado tudo ({CodeEditor.Text.Length:N0} caracteres).";
            }
        }
        else if (TxtFindStatus is not null)
        {
            TxtFindStatus.Text = "Falha ao aceder à área de transferência.";
        }
    }

    private void BtnCopySelection_Click(object sender, RoutedEventArgs e)
    {
        var selected = CodeEditor.SelectedText;
        if (string.IsNullOrEmpty(selected))
        {
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = "Seleccione texto no editor (arrastar com o rato) e volte a clicar em Selecção.";
            }

            CodeEditor.TextArea.Focus();
            return;
        }

        // Reaplica a selecção para ficar visível (âmbar) e copia.
        var start = CodeEditor.SelectionStart;
        var length = CodeEditor.SelectionLength;
        CodeEditor.Select(start, length);
        CodeEditor.TextArea.Focus();
        if (!DarkSyntaxHighlighting.TrySetClipboard(selected))
        {
            if (TxtFindStatus is not null)
            {
                TxtFindStatus.Text = "Falha ao aceder à área de transferência.";
            }

            return;
        }

        if (TxtFindStatus is not null)
        {
            var preview = selected.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (preview.Length > 72)
            {
                preview = preview[..72] + "…";
            }

            TxtFindStatus.Text = $"Selecção copiada ({selected.Length:N0} car.): {preview}";
        }
    }

    private async void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (_scanService.CurrentWorkspace is null)
        {
            MessageBox.Show("Execute primeiro uma recolha.", "Exportação", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "ZIP (*.zip)|*.zip",
            FileName = $"phc-personalizacoes-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            TxtExportStatus.Text = "A exportar...";
            await _exportService.ExportCurrentAsync(dialog.FileName);
            TxtExportStatus.Text = "Exportado: " + dialog.FileName;
        }
        catch (Exception ex)
        {
            TxtExportStatus.Text = ex.Message;
        }
    }

    private async void BtnSchemaSnapshot_Click(object sender, RoutedEventArgs e)
    {
        var request = BuildRequest();
        if (string.IsNullOrWhiteSpace(request.Database))
        {
            MessageBox.Show("Indique a base de dados na página Ligação.", "Schema Snapshot", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "ZIP schema snapshot (*.zip)|*.zip",
            FileName = $"database-schema-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var includeSql = ChkSchemaIncludeSql.IsChecked == true;
        var options = new SchemaSnapshotOptions
        {
            IncludeSqlDefinitions = includeSql,
            FailOnPrivacyFindings = !includeSql
        };

        try
        {
            TxtSchemaSnapshotStatus.Text = "A gerar schema snapshot...";
            var result = await _schemaSnapshotService.ExportZipAsync(request, dialog.FileName, options);
            if (!result.Succeeded)
            {
                TxtSchemaSnapshotStatus.Text = "Bloqueado por privacidade: "
                    + string.Join("; ", result.Privacy.Findings.Select(f => f.Message));
                MessageBox.Show(
                    "A exportação foi bloqueada pela validação de privacidade. Remova definições SQL ou revise o conteúdo.",
                    "Schema Snapshot",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            TxtSchemaSnapshotStatus.Text =
                $"Exportado: {result.ZipPath} · hash={result.SnapshotHash} · privacyOK={result.Privacy.IsSafe}";
        }
        catch (Exception ex)
        {
            TxtSchemaSnapshotStatus.Text = ex.Message;
            MessageBox.Show(ex.Message, "Schema Snapshot", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task RefreshViewsAsync()
    {
        var summary = await _inventoryService.GetSummaryAsync();
        if (summary is null)
        {
            DashboardPresenter.RenderEmpty(
                TxtDashInstallation,
                TxtDashStatus,
                TxtDashBadge,
                BadgeDashStatus,
                PanelKpiCards,
                TxtDashCaptureSummary,
                PanelTopColumns,
                PanelJunkTables,
                TxtDashJunkSummary,
                PanelChartActivity,
                PanelChartPersonalizations,
                PanelChartStructure,
                TxtIssuesSummary,
                LstIssues,
                TxtUsageHeadline,
                TxtUsageNarrative,
                PanelUsageAlerts,
                PanelUsageSignals,
                PanelUsageModules,
                PanelUsageVolumes,
                TxtUsageConfidence,
                PanelInstallMeta);
            GridRelations.ItemsSource = null;
            TxtAnalysisEmpty.Visibility = Visibility.Visible;
            return;
        }

        var issues = await _inventoryService.GetIssuesAsync();
        var issueLines = issues.Select(i => $"[{i.Severity}] {i.Code}: {i.Message}" +
                                            (i.ObjectName is null ? string.Empty : $" ({i.ObjectName})")).ToList();
        var allObjects = await _inventoryService.SearchObjectsAsync(null, null);
        var captureMeta = await _inventoryService.GetCaptureMetadataAsync();
        var coverages = captureMeta?.Coverage;

        DashboardPresenter.Render(
            summary,
            issueLines,
            allObjects,
            TxtDashInstallation,
            TxtDashStatus,
            TxtDashBadge,
            BadgeDashStatus,
            PanelKpiCards,
            TxtDashCaptureSummary,
            PanelTopColumns,
            PanelJunkTables,
            TxtDashJunkSummary,
            PanelChartActivity,
            PanelChartPersonalizations,
            PanelChartStructure,
            TxtIssuesSummary,
            LstIssues,
            FriendlyKind,
            TxtUsageHeadline,
            TxtUsageNarrative,
            PanelUsageAlerts,
            PanelUsageSignals,
            PanelUsageModules,
            PanelUsageVolumes,
            TxtUsageConfidence,
            PanelInstallMeta,
            coverages,
            issues);

        await LoadAnalysisRelationsAsync();
        await LoadObjectsAsync();
    }

    /// <summary>
    /// Análise: ligações PHC de <c>dbo.rel</c>/<c>dbo.dtl</c> (declaradas) + FK SQL derivadas.
    /// </summary>
    private async Task LoadAnalysisRelationsAsync()
    {
        var rows = new List<AnalysisRelationRow>();

        var declared = await _inventoryService.GetDeclaredRelationsAsync();
        foreach (var d in declared)
        {
            rows.Add(AnalysisRelationRow.FromDeclared(d));
        }

        var derived = await _inventoryService.GetRelationsAsync();
        foreach (var r in derived)
        {
            if (string.Equals(r.RelationType, "inference.schema.system_like", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rows.Add(AnalysisRelationRow.FromDerived(r));
        }

        rows = rows
            .OrderBy(r => r.Layer, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.RelationType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.FromObjectId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ToObjectId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        GridRelations.ItemsSource = rows;
        var empty = rows.Count == 0;
        PanelAnalysisEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        TxtAnalysisEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        var declaredCount = declared.Count;
        var derivedCount = rows.Count - declaredCount;
        TxtAnalysisCount.Text = empty
            ? "Sem relações no workspace — execute uma recolha com o collector de relações declaradas."
            : $"{rows.Count:N0} ligações · {declaredCount:N0} declaradas (dbo.rel / dbo.dtl) · {derivedCount:N0} derivadas (FK SQL)";
    }

    private async Task LoadObjectsAsync()
    {
        var search = string.IsNullOrWhiteSpace(TxtSearch.Text) ? null : TxtSearch.Text.Trim();
        _lastListSearch = search;

        var kind = (CmbObjectKind.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(kind))
        {
            kind = null;
        }

        // Com texto de pesquisa e "todos os tipos": atravessa tipos (desenvolvimento completo).
        // Com tipo escolhido: pesquisa + tipo em conjunto.
        var queryKind = kind;
        if (!string.IsNullOrWhiteSpace(search) && kind is null)
        {
            queryKind = null;
        }

        var estadoFilter = (CmbEstado.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(estadoFilter))
        {
            estadoFilter = null;
        }

        var sort = (CmbSort.SelectedItem as ComboBoxItem)?.Tag as string ?? "kind";

        var objects = await _inventoryService.SearchObjectsAsync(queryKind, search);
        var filtered = objects
            .Where(IncludeInExplorer)
            .Select(o =>
            {
                var estado = TryReadEstado(o.SummaryJson);
                return (Obj: o, Estado: estado);
            })
            .Where(x => estadoFilter is null
                        || string.Equals(x.Estado, estadoFilter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        filtered = sort switch
        {
            "name" => filtered
                .OrderBy(x => x.Obj.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Obj.Kind, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "inactive" => filtered
                .OrderByDescending(x => string.Equals(x.Estado, "Inactivo", StringComparison.OrdinalIgnoreCase))
                .ThenBy(x => FriendlyKind(x.Obj.Kind), StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Obj.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => filtered
                .OrderBy(x => FriendlyKind(x.Obj.Kind), StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Obj.SchemaName ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Obj.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        // Accordion: categorias fechadas por defeito.
        // Só abre com filtro de tipo, texto de pesquisa, ou uma única categoria.
        var expandAllMatches = !string.IsNullOrWhiteSpace(search);
        var expandSpecificKind = kind is not null;
        var kindCount = filtered.Select(x => x.Obj.Kind).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var expandSingleKind = kindCount == 1;

        var grouped = filtered
            .GroupBy(x => x.Obj.Kind)
            .OrderBy(g => FriendlyKind(g.Key), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var items = g.Select(x =>
                {
                    var scope = x.Obj.SchemaName;
                    var title = string.IsNullOrWhiteSpace(scope) ? x.Obj.Name : $"{scope} · {x.Obj.Name}";
                    var display = x.Estado is null ? title : $"{title} · {x.Estado}";
                    return new ObjectListItem(x.Obj.ObjectId, display);
                }).ToList();

                var expand = expandSpecificKind || expandAllMatches || expandSingleKind;
                return new ExplorerGroup(FriendlyKind(g.Key), g.Key, items, expand);
            })
            .ToList();

        _groups.Clear();
        foreach (var group in grouped)
        {
            _groups.Add(group);
        }

        ClearObjectDetail();

        if (TxtResultCount is not null)
        {
            var total = filtered.Count;
            var parts = new List<string>
            {
                $"{_groups.Count} categorias",
                $"{total} objectos"
            };
            if (search is not null)
            {
                parts.Add($"texto “{search}”");
            }

            if (kind is not null)
            {
                parts.Add(FriendlyKind(kind));
            }

            if (estadoFilter is not null)
            {
                parts.Add(estadoFilter);
            }

            TxtResultCount.Text = string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Explorador: só personalizações + estrutura custom (<c>u_*</c>).
    /// Sem schemas, índices, colunas estruturais em massa, nem dbo.campos.
    /// </summary>
    private static bool IncludeInExplorer(TechnicalObjectRecord o)
    {
        if (o.Kind is ObjectKind.Index or ObjectKind.Schema or ObjectKind.Column
            or ObjectKind.Database)
        {
            return false;
        }

        if (o.Kind == ObjectKind.PhcCampoDefinition)
        {
            return true;
        }

        if (o.Kind is ObjectKind.Table or ObjectKind.PrimaryKey
            or ObjectKind.ForeignKey or ObjectKind.Trigger)
        {
            var parts = o.ObjectId.Split(':', 2);
            var path = parts.Length == 2 ? parts[1] : o.ObjectId;
            var tablePart = o.Kind == ObjectKind.Table
                ? o.Name
                : path.Split('.') is { Length: >= 2 } segs ? segs[1] : o.Name;

            return tablePart.StartsWith("u_", StringComparison.OrdinalIgnoreCase);
        }

        // Campos de utilizador = colunas u_* (já são não-padrão PHC).
        // Excluir u_* em tabelas BACKUP%/BAK* (ex.: BackUpbo300003) — lixo residual, não personalização activa.
        if (o.Kind == ObjectKind.PhcUserField)
        {
            return o.Name.StartsWith("u_", StringComparison.OrdinalIgnoreCase)
                && !DatabaseJunkHeuristics.IsUserFieldOnBackupTable(o);
        }

        return true;
    }

    private static string? TryReadEstado(string? summaryJson)
    {
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("estado", out var estadoEl)
                && estadoEl.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(estadoEl.GetString()))
            {
                return estadoEl.GetString();
            }

            foreach (var prop in new[] { "inactivo", "inativo" })
            {
                if (!root.TryGetProperty(prop, out var flag))
                {
                    continue;
                }

                var inactive = flag.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => flag.TryGetInt64(out var n) ? n != 0 : flag.GetDouble() != 0,
                    JsonValueKind.String => IsInactiveString(flag.GetString()),
                    _ => false
                };
                return inactive ? "Inactivo" : "Activo";
            }
        }
        catch
        {
            // metadados opcionais
        }

        return null;
    }

    private static bool IsInactiveString(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        s = s.Trim();
        return s.Equals("true", StringComparison.OrdinalIgnoreCase)
               || s.Equals("1", StringComparison.Ordinal)
               || s.Equals(".t.", StringComparison.OrdinalIgnoreCase);
    }

    private static string FriendlyKind(string kind) => kind switch
    {
        "phc.event" => "Evento",
        "phc.web_event" => "Evento Web",
        "phc.user_rule" => "Regra",
        "phc.web_user_rule" => "Regra Web",
        "phc.default_value" => "Valor por defeito",
        "phc.web_default_value" => "Valor por defeito Web",
        "phc.user_field" => "Colunas u_* (SQL)",
        "phc.campo_definition" => "Campos (ficha PHC)",
        "phc.hotkey" => "Tecla",
        "phc.web_script" => "Script Web",
        "phc.user_javascript" => "JavaScript utilizador",
        "phc.web_cssjs" => "CSS/JS Web",
        "phc.hidden_grid" => "Grelha oculta",
        "phc.info_panel" => "Painel de informação",
        "phc.info_panel_page" => "Página de painel",
        "phc.custom_screen" => "Personalização de ecrã",
        "phc.user_tsql_function" => "Função T-SQL",
        "phc.data_dictionary" => "Dicionário de dados",
        "phc.stock_dimensions" => "Dimensões de stock",
        "table" => "Tabelas u_*",
        "view" => "Views",
        "trigger" => "Triggers",
        "stored_procedure" => "Procedures",
        "foreign_key" => "FK",
        "primary_key" => "PK",
        _ => kind
    };

    private static string FormatObjectTitleCore(TechnicalObjectRecord obj)
    {
        if ((string.Equals(obj.Kind, "phc.custom_screen", StringComparison.OrdinalIgnoreCase)
             || string.Equals(obj.Kind, "phc.event", StringComparison.OrdinalIgnoreCase)
             || string.Equals(obj.Kind, "phc.web_event", StringComparison.OrdinalIgnoreCase)
             || string.Equals(obj.Kind, "phc.info_panel", StringComparison.OrdinalIgnoreCase)
             || string.Equals(obj.Kind, "phc.info_panel_page", StringComparison.OrdinalIgnoreCase)
             || string.Equals(obj.Kind, "phc.hidden_grid", StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrWhiteSpace(obj.SchemaName))
        {
            return $"{obj.SchemaName} · {obj.Name}";
        }

        return obj.SchemaName is null ? obj.Name : obj.SchemaName + "." + obj.Name;
    }

    private static string? TryReadSummaryString(string? summaryJson, string property)
    {
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(summaryJson);
            if (doc.RootElement.TryGetProperty(property, out var el)
                && el.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var s = el.GetString();
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            }
        }
        catch
        {
            // metadados opcionais
        }

        return null;
    }

    private static int? TryReadSummaryInt(string? summaryJson, string property)
    {
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(summaryJson);
            if (!doc.RootElement.TryGetProperty(property, out var el))
            {
                return null;
            }

            if (el.ValueKind == System.Text.Json.JsonValueKind.Number && el.TryGetInt32(out var n))
            {
                return n;
            }

            if (el.ValueKind == System.Text.Json.JsonValueKind.String
                && int.TryParse(el.GetString(), out var parsed))
            {
                return parsed;
            }
        }
        catch
        {
            // metadados opcionais
        }

        return null;
    }

    /// <summary>
    /// Metadados de inventário SQL (summary JSON) → texto legível no Explorador.
    /// </summary>
    private static string FormatTableOrViewMetadataDisplay(string kind, string json, string? tableName)
    {
        var isView = string.Equals(kind, ObjectKind.View, StringComparison.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(isView ? "Vista SQL Server" : "Tabela SQL Server");
            sb.AppendLine("Origem: inventário de estrutura (sys.tables / sys.views)");
            sb.AppendLine();

            if (PhcKnownAddonCatalog.TryGetPackageLabel(tableName, out var package))
            {
                sb.AppendLine($"Pacote: {package}");
            }

            if (root.TryGetProperty("typeDesc", out var typeDesc) && typeDesc.ValueKind == JsonValueKind.String)
            {
                sb.AppendLine($"Tipo SQL: {typeDesc.GetString()}");
            }

            if (root.TryGetProperty("classification", out var classification)
                && classification.ValueKind == JsonValueKind.String)
            {
                sb.AppendLine($"Classificação: {FormatTableClassification(classification.GetString(), tableName)}");
            }

            if (root.TryGetProperty("isMsShipped", out var ms))
            {
                var shipped = ms.ValueKind == JsonValueKind.True
                    || (ms.ValueKind == JsonValueKind.String && ms.GetString() is "true" or "1");
                sb.AppendLine($"Objecto de sistema Microsoft: {(shipped ? "Sim" : "Não")}");
            }

            if (root.TryGetProperty("columnCount", out var cols) && cols.TryGetInt32(out var colN))
            {
                sb.AppendLine($"Colunas: {colN:N0}");
            }

            if (root.TryGetProperty("userFieldCount", out var uf) && uf.TryGetInt32(out var ufN))
            {
                sb.AppendLine($"Campos u_*: {ufN:N0}");
            }

            if (root.TryGetProperty("rowCount", out var rows) && rows.TryGetInt64(out var rowN))
            {
                sb.AppendLine($"Linhas (aprox.): {rowN:N0}");
            }

            if (root.TryGetProperty("sizeKb", out var size) && size.TryGetInt64(out var sizeN))
            {
                sb.AppendLine(sizeN < 1024
                    ? $"Tamanho: {sizeN:N0} KB"
                    : $"Tamanho: {sizeN / 1024.0:0.#} MB");
            }

            if (root.TryGetProperty("inInstallationDictionary", out var inDic))
            {
                var label = inDic.ValueKind switch
                {
                    JsonValueKind.True => "Sim",
                    JsonValueKind.False => "Não",
                    _ => "(n/d)"
                };
                sb.AppendLine($"No dicionário PHC (dbo.dic): {label}");
            }

            if (root.TryGetProperty("createDate", out var created) && created.ValueKind == JsonValueKind.String
                && DateTime.TryParse(created.GetString(), out var createdAt))
            {
                sb.AppendLine($"Criada: {createdAt.ToLocalTime():yyyy-MM-dd HH:mm}");
            }

            if (root.TryGetProperty("modifyDate", out var modified) && modified.ValueKind == JsonValueKind.String
                && DateTime.TryParse(modified.GetString(), out var modifiedAt))
            {
                sb.AppendLine($"Alterada: {modifiedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
            }

            if (root.TryGetProperty("objectId", out var oid))
            {
                sb.AppendLine($"object_id SQL: {oid}");
            }

            return sb.ToString().TrimEnd();
        }
        catch
        {
            return json;
        }
    }

    private static string FormatTableClassification(string? code, string? tableName = null)
    {
        if (PhcKnownAddonCatalog.TryGetPackageLabel(tableName, out var package))
        {
            return $"{package} (software externo — não é lixo)";
        }

        return code switch
        {
            TableInventoryClassification.CandidateCustom => "candidato a custom (nome u_*)",
            TableInventoryClassification.SqlSystem => "sistema SQL Server",
            TableInventoryClassification.ApplicationOrUnknown => "aplicação / desconhecido",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    /// <summary>
    /// Traduz dumps antigos (nomes de coluna) para rótulos do Framework PHC.
    /// </summary>
    private static string? FormatDefinitionForDisplay(string kind, string? text, string? objectName = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (string.Equals(kind, "phc.event", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "phc.web_event", StringComparison.OrdinalIgnoreCase))
        {
            return PhcKnowledgeScanner.Collectors.Phc.PhcEventPresentation.FormatLegacyDump(text);
        }

        if (string.Equals(kind, "phc.user_rule", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "phc.web_user_rule", StringComparison.OrdinalIgnoreCase))
        {
            return PhcKnowledgeScanner.Collectors.Phc.PhcUserRulePresentation.FormatLegacyDump(text);
        }

        if (string.Equals(kind, "phc.default_value", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "phc.web_default_value", StringComparison.OrdinalIgnoreCase))
        {
            return PhcKnowledgeScanner.Collectors.Phc.PhcDefaultValuePresentation.FormatLegacyDump(text);
        }

        if (string.Equals(kind, "phc.user_field", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "phc.campo_definition", StringComparison.OrdinalIgnoreCase))
        {
            return PhcKnowledgeScanner.Collectors.Phc.PhcUserFieldPresentation.FormatLegacyDump(text);
        }

        if (string.Equals(kind, "phc.info_panel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, "phc.info_panel_page", StringComparison.OrdinalIgnoreCase))
        {
            return PhcKnowledgeScanner.Collectors.Phc.PhcInfoPanelPresentation.FormatLegacyDump(text);
        }

        if (string.Equals(kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase)
            || string.Equals(kind, ObjectKind.View, StringComparison.OrdinalIgnoreCase))
        {
            return FormatTableOrViewMetadataDisplay(kind, text, objectName);
        }

        if (!string.Equals(kind, "phc.custom_screen", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        if (!text.Contains("* FORMB", StringComparison.Ordinal)
            && !text.Contains("* ecran:", StringComparison.Ordinal))
        {
            return text;
        }

        string? stamp = null, ecran = null, ecrannm = null, nome = null, tabela = null,
            descricao = null, defeito = null, ordem = null, estado = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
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

            var key = body[..idx].Trim();
            var val = body[(idx + 1)..].Trim();
            switch (key.ToLowerInvariant())
            {
                case "stamp": stamp = val; break;
                case "ecran": ecran = val; break;
                case "ecrannm": ecrannm = val; break;
                case "nome": nome = val; break;
                case "tabela": tabela = val; break;
                case "descricao": descricao = val; break;
                case "defeito": defeito = val; break;
                case "ordem": ordem = val; break;
                case "estado": estado = val; break;
            }
        }

        static string SimNao(string? v) =>
            string.IsNullOrWhiteSpace(v) ? "Não"
            : v.Equals("True", StringComparison.OrdinalIgnoreCase)
              || v.Equals("1", StringComparison.Ordinal)
              || v.Equals(".T.", StringComparison.OrdinalIgnoreCase)
                ? "Sim" : "Não";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Personalização de ecrã — Framework PHC (Supervisor → Ecrãs Personalizados)");
        sb.AppendLine("Origem: dbo.formb");
        sb.AppendLine();
        sb.AppendLine($"Nome: {(string.IsNullOrWhiteSpace(nome) ? "(sem nome)" : nome)}");
        sb.AppendLine(
            string.IsNullOrWhiteSpace(ecrannm)
                ? $"Ecrã principal: {(string.IsNullOrWhiteSpace(ecran) ? "(n/d)" : ecran)}"
                : $"Ecrã principal: {ecran} — {ecrannm}");
        sb.AppendLine(
            string.IsNullOrWhiteSpace(tabela)
                ? "Tabela / tipo de documento: (não definido neste registo)"
                : $"Tabela / tipo de documento: {tabela}");
        sb.AppendLine(
            string.IsNullOrWhiteSpace(descricao)
                ? "Descrição: (vazia)"
                : $"Descrição: {descricao}");
        sb.AppendLine($"Desenho por defeito: {SimNao(defeito)}");
        if (!string.IsNullOrWhiteSpace(ordem))
        {
            sb.AppendLine($"Ordem de activação: {ordem}");
        }

        if (!string.IsNullOrWhiteSpace(estado))
        {
            sb.AppendLine($"Estado: {estado}");
        }

        if (!string.IsNullOrWhiteSpace(stamp))
        {
            sb.AppendLine($"Stamp: {stamp.Replace(',', '.')}");
        }

        sb.AppendLine();
        sb.AppendLine(
            "Nota: esta recolha só tinha metadados FORMB. Faça nova recolha para listar aqui os objectos FORMC (controlos e código).");
        return sb.ToString();
    }

    private async Task<string> AppendLinkedFormcChildrenAsync(string parentObjectId, string text)
    {
        try
        {
            var all = await _inventoryService.SearchObjectsAsync(null, null);
            var children = all
                .Where(o => string.Equals(o.ParentObjectId, parentObjectId, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(o.ParentObjectId, parentObjectId.Replace(',', '.'), StringComparison.OrdinalIgnoreCase)
                            || string.Equals(o.ParentObjectId, parentObjectId.Replace('.', ','), StringComparison.OrdinalIgnoreCase))
                .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // idustamp no summary pode apontar para o formb mesmo sem parent_object_id normalizado
            if (children.Count == 0)
            {
                var stamp = parentObjectId.Contains(':')
                    ? parentObjectId[(parentObjectId.IndexOf(':') + 1)..]
                    : parentObjectId;
                var stampDot = stamp.Replace(',', '.');
                var stampComma = stamp.Replace('.', ',');
                children = all
                    .Where(o => string.Equals(o.Kind, "phc.hidden_grid", StringComparison.OrdinalIgnoreCase)
                                && (o.SummaryJson?.Contains(stampDot, StringComparison.OrdinalIgnoreCase) == true
                                    || o.SummaryJson?.Contains(stampComma, StringComparison.OrdinalIgnoreCase) == true))
                    .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (children.Count == 0)
            {
                return text;
            }

            var sb = new System.Text.StringBuilder(text.TrimEnd());
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("================================================================================");
            sb.AppendLine($"Objectos ligados já recolhidos — {children.Count} (parcial; nova recolha traz o inventário FORMC completo)");
            sb.AppendLine("================================================================================");
            var i = 0;
            foreach (var child in children)
            {
                i++;
                sb.AppendLine();
                sb.AppendLine($"[{i}] {child.Name}");
                if (!string.IsNullOrWhiteSpace(child.DefinitionArtifactId))
                {
                    var childText = await _inventoryService.GetArtifactTextAsync(child.DefinitionArtifactId);
                    if (!string.IsNullOrWhiteSpace(childText))
                    {
                        foreach (var line in childText.Replace("\r\n", "\n").Split('\n'))
                        {
                            sb.AppendLine("    " + line);
                        }
                    }
                }
            }

            return sb.ToString();
        }
        catch
        {
            return text;
        }
    }

    internal void OnProgress(ScanProgressEvent progress)
    {
        Dispatcher.Invoke(() =>
        {
            TxtProgressStage.Text = progress.Stage;
            TxtProgressDetail.Text =
                $"{progress.CollectorDisplayName ?? "(orquestração)"} — {progress.Message}";
            if (progress.PercentComplete is double p)
            {
                ProgressBarScan.Value = p;
            }

            TxtStatProcessed.Text = $"Processados: {progress.ObjectsProcessed}";
            TxtStatSuccess.Text = $"Sucessos: {progress.SuccessCount}";
            TxtStatWarnings.Text = $"Avisos: {progress.WarningCount}";
            TxtStatErrors.Text = $"Falhas: {progress.ErrorCount}";
            TxtProgressElapsed.Text = $"Duração: {progress.Elapsed:hh\\:mm\\:ss}";
            AppendLog($"[{progress.Elapsed:mm\\:ss}] {progress.Message}");
        }, DispatcherPriority.Background);
    }

    private void AppendLog(string line)
    {
        _progressLog.Insert(0, line);
        while (_progressLog.Count > 500)
        {
            _progressLog.RemoveAt(_progressLog.Count - 1);
        }
    }

    private sealed class UiProgressSink(MainWindow window) : IScanProgressSink
    {
        public void Report(ScanProgressEvent progress) => window.OnProgress(progress);
    }

    private sealed record ObjectListItem(string ObjectId, string Display);

    private sealed record InventoryTableListItem(string ObjectId, string Display);

    /// <summary>Linha da grelha Análise (declaradas PHC + derivadas SQL).</summary>
    private sealed record AnalysisRelationRow(
        string Layer,
        string RelationType,
        string FromObjectId,
        string ToObjectId,
        string Confidence,
        string ValidationState,
        string Explanation)
    {
        public static AnalysisRelationRow FromDeclared(DeclaredRelationRecord d)
        {
            var from = FormatDeclaredEndpoint(d.FromTableName, d.FromTable, d.FromObjectId);
            var to = FormatDeclaredEndpoint(d.ToTableName, d.ToTable, d.ToObjectId);
            var tipo = string.Equals(d.SourceType, DeclaredRelationSourceTypes.PhcRel, StringComparison.OrdinalIgnoreCase)
                ? "dbo.rel"
                : string.Equals(d.SourceType, DeclaredRelationSourceTypes.PhcDtl, StringComparison.OrdinalIgnoreCase)
                    ? "dbo.dtl"
                    : d.SourceType;
            var confidence = d.CorrespondenceKind switch
            {
                DeclaredRelationCorrespondenceKind.Exact => "Exacta",
                DeclaredRelationCorrespondenceKind.Probable => "Provável",
                _ => "—"
            };
            var validation = FormatDeclaredValidation(d.FromTableResolution, d.ToTableResolution);
            var expr = string.IsNullOrWhiteSpace(d.OriginalExpression)
                ? "(sem expressão)"
                : d.OriginalExpression.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (expr.Length > 180)
            {
                expr = expr[..177] + "…";
            }

            return new AnalysisRelationRow(
                "Declarada",
                tipo,
                from,
                to,
                confidence,
                validation,
                expr);
        }

        public static AnalysisRelationRow FromDerived(DerivedRelationRecord r)
        {
            var layer = r.Layer switch
            {
                KnowledgeLayer.Fact => "Facto",
                KnowledgeLayer.Relation => "Derivada",
                KnowledgeLayer.Inference => "Inferência",
                _ => r.Layer.ToString()
            };
            var confidence = r.Confidence is null ? "—" : r.Confidence.Value.ToString("0.##");
            var explanation = string.IsNullOrWhiteSpace(r.Explanation)
                ? (string.IsNullOrWhiteSpace(r.Evidence) ? "—" : r.Evidence)
                : r.Explanation;
            if (explanation.Length > 180)
            {
                explanation = explanation[..177] + "…";
            }

            return new AnalysisRelationRow(
                layer,
                r.RelationType,
                StripTablePrefix(r.FromObjectId),
                StripTablePrefix(r.ToObjectId),
                confidence,
                string.IsNullOrWhiteSpace(r.ValidationState) ? "—" : r.ValidationState,
                explanation);
        }

        private static string FormatDeclaredEndpoint(string? name, string raw, string? objectId)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            if (!string.IsNullOrWhiteSpace(objectId))
            {
                return StripTablePrefix(objectId);
            }

            return string.IsNullOrWhiteSpace(raw) ? "(n/d)" : raw;
        }

        private static string FormatDeclaredValidation(
            TableReferenceResolution from,
            TableReferenceResolution to)
        {
            static string One(TableReferenceResolution r) => r switch
            {
                TableReferenceResolution.Resolved => "ok",
                TableReferenceResolution.Ambiguous => "ambígua",
                TableReferenceResolution.Unresolved => "não resolvida",
                _ => r.ToString()
            };

            return $"de:{One(from)} → para:{One(to)}";
        }

        private static string StripTablePrefix(string id) => UiTableNames.StripDefaultSchema(id);
    }

    private sealed class ExplorerGroup : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isExpanded;

        public ExplorerGroup(string title, string kind, IReadOnlyList<ObjectListItem> items, bool isExpanded)
        {
            Title = title;
            Kind = kind;
            Items = items;
            _isExpanded = isExpanded;
        }

        public string Title { get; }
        public string Kind { get; }
        public IReadOnlyList<ObjectListItem> Items { get; }
        public int Count => Items.Count;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value)
                {
                    return;
                }

                _isExpanded = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}
