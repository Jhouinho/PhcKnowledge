# Read-only queries against CSDefault202603. Credentials from ConsoleApp/appsettings.Local.json only.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data

$outDir = Join-Path $PSScriptRoot '..\docs\artifacts\sql-csdefault-2026-12-10'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$cfgPath = 'C:\Users\User\Documents\joao_lopes\ConsoleApp\appsettings.Local.json'
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
$cs = $cfg.ConnectionStrings.PhcDatabase -replace 'Database=MRitmo', 'Database=CSDefault202603'

function Invoke-QueryToFile {
    param(
        [System.Data.SqlClient.SqlConnection]$Connection,
        [string]$Sql,
        [string]$OutPath,
        [int]$MaxRows = 5000
    )
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = $Sql
    $cmd.CommandTimeout = 120
    $reader = $cmd.ExecuteReader()
    $sb = New-Object System.Text.StringBuilder
    $cols = @()
    for ($i = 0; $i -lt $reader.FieldCount; $i++) { $cols += $reader.GetName($i) }
    [void]$sb.AppendLine(($cols -join "`t"))
    $n = 0
    while ($reader.Read() -and $n -lt $MaxRows) {
        $vals = @()
        for ($i = 0; $i -lt $reader.FieldCount; $i++) {
            if ($reader.IsDBNull($i)) { $vals += '' }
            else {
                $v = $reader.GetValue($i)
                if ($v -is [datetime]) { $vals += $v.ToString('yyyy-MM-dd HH:mm:ss') }
                elseif ($v -is [bool] -or $v -is [byte]) { $vals += [int]$v }
                else { $vals += (($v.ToString() -replace "`r|`n|`t", ' ').Trim()) }
            }
        }
        [void]$sb.AppendLine(($vals -join "`t"))
        $n++
    }
    $reader.Close()
    [System.IO.File]::WriteAllText($OutPath, $sb.ToString(), [System.Text.UTF8Encoding]::new($false))
    Write-Output ("wrote {0} rows={1}" -f (Split-Path $OutPath -Leaf), $n)
}

$conn = New-Object System.Data.SqlClient.SqlConnection $cs
$conn.Open()
Write-Output ("connected " + $conn.Database)

# 1) Schema TS/TS2/CM2
Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '01-schema-ts-ts2-cm2.tsv') -Sql @"
SELECT SCHEMA_NAME(t.schema_id) AS esquema, t.name AS tabela, c.column_id, c.name AS coluna,
       ty.name AS tipo, c.max_length, c.precision, c.scale, c.is_nullable
FROM sys.tables AS t
INNER JOIN sys.columns AS c ON c.object_id = t.object_id
INNER JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
WHERE SCHEMA_NAME(t.schema_id) = 'dbo' AND t.name IN ('TS', 'TS2', 'CM2')
ORDER BY t.name, c.column_id;
"@

# Helper: list columns of a table
function Get-TableColumns([System.Data.SqlClient.SqlConnection]$Connection, [string]$Table) {
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = "SELECT c.name FROM sys.columns c WHERE c.object_id = OBJECT_ID(@t) ORDER BY c.column_id"
    $null = $cmd.Parameters.AddWithValue('@t', "dbo.$Table")
    $r = $cmd.ExecuteReader(); $list = @(); while ($r.Read()) { $list += $r.GetString(0) }; $r.Close(); return $list
}

$tsCols = Get-TableColumns $conn 'TS'
$ts2Cols = Get-TableColumns $conn 'TS2'
$cm2Cols = Get-TableColumns $conn 'CM2'
Write-Output ("TS cols={0} TS2 cols={1} CM2 cols={2}" -f $tsCols.Count, $ts2Cols.Count, $cm2Cols.Count)

function Pick-Cols([string[]]$Have, [string[]]$Want) {
    return @($Want | Where-Object { $Have -contains $_ })
}

$tsWant = Pick-Cols $tsCols @('ndos','nmdos','tsstamp','stocks','cmstocks','cm2stocks','trfa','producao','cativo','rescli','resfor')
$ts2Want = Pick-Cols $ts2Cols @('ts2stamp','trocaequi','precativo','cativo')
$tsSelect = ($tsWant | ForEach-Object { "ts.$_" }) -join ', '
$ts2Select = if ($ts2Want.Count) { ', ' + (($ts2Want | ForEach-Object { "ts2.$_" }) -join ', ') } else { '' }

Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '02-ts-ndos5-key.tsv') -Sql ("SELECT {0} FROM dbo.TS WHERE ndos = 5;" -f ($tsWant -join ', '))

Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '03-ts-ts2-ndos5-key.tsv') -Sql @"
SELECT $tsSelect$ts2Select
FROM dbo.TS AS ts
LEFT JOIN dbo.TS2 AS ts2 ON ts.tsstamp = ts2.ts2stamp
WHERE ts.ndos = 5;
"@

Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '04-cm2-schema.tsv') -Sql @"
SELECT c.column_id, c.name AS coluna, ty.name AS tipo, c.is_nullable
FROM sys.columns c
INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID('dbo.CM2')
ORDER BY c.column_id;
"@

# Prefer code column names present in CM2
$codeCol = @('cm','cm2','codigo') | Where-Object { $cm2Cols -contains $_ } | Select-Object -First 1
$cm2Want = Pick-Cols $cm2Cols @($codeCol,'cmdesc','descricao','mudapcpond','mudapcult','sinal','tipo','entrada','saida','folansl','trfa')
if (-not $codeCol) { $cm2Want = $cm2Cols | Select-Object -First 20 }

Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '04-cm2-all.tsv') -Sql ("SELECT {0} FROM dbo.CM2 ORDER BY 1;" -f ($cm2Want -join ', ')) -MaxRows 2000

if ($codeCol) {
    Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '04-cm2-codes-48-98.tsv') -Sql ("SELECT {0} FROM dbo.CM2 WHERE CAST({1} AS varchar(20)) IN ('48','98');" -f ($cm2Want -join ', '), $codeCol)
}

# 5) BIPRECAT schema + related
Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '05-biprecat-schema.tsv') -Sql @"
SELECT t.name AS tabela, c.column_id, c.name AS coluna, ty.name AS tipo, c.max_length, c.precision, c.scale, c.is_nullable
FROM sys.tables t
INNER JOIN sys.columns c ON c.object_id = t.object_id
INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
WHERE SCHEMA_NAME(t.schema_id)='dbo' AND t.name IN ('BIPRECAT','EBIPRECAT','BI2')
ORDER BY t.name, c.column_id;
"@

Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '05-biprecat-keys-indexes.tsv') -Sql @"
SELECT o.name AS object_name, i.name AS index_name, i.is_primary_key, i.is_unique, c.name AS column_name, ic.key_ordinal
FROM sys.indexes i
INNER JOIN sys.objects o ON o.object_id = i.object_id
INNER JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE o.name IN ('BIPRECAT','EBIPRECAT') AND SCHEMA_NAME(o.schema_id)='dbo'
ORDER BY o.name, i.name, ic.key_ordinal;
"@

$countSql = @"
SELECT v.tabela,
       CASE
         WHEN OBJECT_ID('dbo.' + v.tabela) IS NULL THEN -1
         WHEN v.tabela='BIPRECAT' THEN (SELECT COUNT(*) FROM dbo.BIPRECAT)
         WHEN v.tabela='EBIPRECAT' THEN (SELECT COUNT(*) FROM dbo.EBIPRECAT)
         WHEN v.tabela='BI' THEN (SELECT COUNT(*) FROM dbo.BI)
         WHEN v.tabela='BO' THEN (SELECT COUNT(*) FROM dbo.BO)
       END AS n
FROM (VALUES ('BIPRECAT'),('EBIPRECAT'),('BI'),('BO')) v(tabela);
"@
Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '05-biprecat-counts.tsv') -Sql $countSql

# 6) Programmable objects mentioning BIPRECAT / SX
Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '06-programmable-biprecat-sx.tsv') -Sql @"
SELECT OBJECT_SCHEMA_NAME(o.object_id) AS esquema, o.name, o.type_desc
FROM sys.sql_modules m
INNER JOIN sys.objects o ON o.object_id = m.object_id
WHERE m.definition LIKE '%BIPRECAT%'
   OR m.definition LIKE '%EBIPRECAT%'
   OR m.definition LIKE '%INSERT INTO SX%'
   OR m.definition LIKE '%UPDATE SX %'
   OR m.definition LIKE '%UPDATE dbo.SX%'
   OR m.definition LIKE '%INSERT INTO SXX%'
   OR m.definition LIKE '%UPDATE SXX %'
ORDER BY o.type_desc, o.name;
"@

# 7) Triggers installed that mention BIPRECAT or SX.stock writes
Invoke-QueryToFile -Connection $conn -OutPath (Join-Path $outDir '07-triggers-biprecat-sx.tsv') -Sql @"
SELECT t.name AS trigger_name, OBJECT_NAME(t.parent_id) AS parent_table, t.is_disabled,
       CASE WHEN OBJECTPROPERTY(t.object_id,'ExecIsEncrypted')=1 THEN 1 ELSE 0 END AS encrypted
FROM sys.triggers t
WHERE PARENT_CLASS = 1
  AND (
    OBJECT_DEFINITION(t.object_id) LIKE '%BIPRECAT%'
    OR OBJECT_DEFINITION(t.object_id) LIKE '%INSERT INTO SX%'
    OR OBJECT_DEFINITION(t.object_id) LIKE '%UPDATE SX%'
    OR OBJECT_DEFINITION(t.object_id) LIKE '%SXX%'
  )
ORDER BY parent_table, trigger_name;
"@

$conn.Close()
Write-Output 'done'
