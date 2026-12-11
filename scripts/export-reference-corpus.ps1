<#
.SYNOPSIS
  Exports a READ-ONLY snapshot of the persisted hype-case registry for the
  offline reference-labeling study.

.DESCRIPTION
  Runs one SELECT against the configured SQL Server database and writes the
  result as JSON. It performs no writes, no schema changes and never calls the
  running API. The exported snapshot is gitignored (artifacts/); the study
  harness itself has no database access and reads only this file.

  Connection defaults match the web host's development connection string.
  Override with -Server / -Database (Integrated Security is used).
#>
param(
    [string]$Server = "localhost",
    [string]$Database = "StockTimeMachineDb",
    [string]$Output = "artifacts/sci005/corpus.json"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Data

$outPath = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\$Output"))
$outDir = Split-Path -Parent $outPath
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$connectionString = "Server=$Server;Database=$Database;Integrated Security=True;TrustServerCertificate=True;"
$query = @"
SELECT
    h.Id,
    h.CompanySymbol,
    CONVERT(varchar(10), h.PeakDate, 23) AS PeakDate,
    CONVERT(varchar(10), h.DecisionDate, 23) AS DecisionDate,
    h.NewsSource,
    h.DailyReturnPct,
    h.FlagsCsv,
    h.Completeness,
    (SELECT s.SignalId FROM HypeCaseSignals s WHERE s.CaseId = h.Id ORDER BY s.SignalId FOR JSON PATH) AS SignalsJson,
    h.CaseJson
FROM HypeCases h
WHERE EXISTS (SELECT 1 FROM HypeCaseSignals s2 WHERE s2.CaseId = h.Id)
ORDER BY h.Id;
"@

$connection = New-Object System.Data.SqlClient.SqlConnection $connectionString
try {
    $connection.Open()
    $command = $connection.CreateCommand()
    $command.CommandText = $query
    $command.CommandTimeout = 120
    $reader = $command.ExecuteReader()
    $rows = New-Object System.Collections.Generic.List[object]
    while ($reader.Read()) {
        $signalsJson = "[]"
        if (-not $reader.IsDBNull(8)) { $signalsJson = $reader.GetString(8) }
        $rows.Add([ordered]@{
            Id             = $reader.GetString(0)
            Symbol         = $reader.GetString(1)
            PeakDate       = $reader.GetString(2)
            DecisionDate   = $reader.GetString(3)
            NewsSource     = $reader.GetString(4)
            DailyReturnPct = [double]$reader.GetDecimal(5)
            FlagsCsv       = $reader.GetString(6)
            Completeness   = $reader.GetString(7)
            SignalsJson    = $signalsJson
            CaseJson       = $reader.GetString(9)
        })
    }
    $reader.Close()
}
finally {
    $connection.Close()
}

$json = $rows | ConvertTo-Json -Depth 8 -Compress
[System.IO.File]::WriteAllText($outPath, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Exported $($rows.Count) signal-bearing cases (read-only) to $outPath"
