<#
.SYNOPSIS
  Exports the READ-ONLY real-data inputs for the offline evaluation runners
  (pooling study, clustering diagnostics, event study).

.DESCRIPTION
  Runs SELECT statements only against the configured SQL Server database and
  writes the runner corpus format under artifacts/ (gitignored):

    embeddings.txt  articleId|SYMBOL|[json array]   (ArticleEmbeddings x NewsArticles)
    prices.csv      SYMBOL|yyyy-MM-dd|close           (PricePoints, corpus symbols)
    anchors.csv     SYMBOL|yyyy-MM-dd|SecFiling|id    (SecFilings, corpus symbols)
    reactions.csv   caseId|SYMBOL|yyyy-MM-dd          (HypeCases peak dates)
    scores.csv      SYMBOL|yyyy-MM-dd|score           (HypeCases platform scores)
    manifest.json   row counts and date ranges

  It performs no writes, no schema changes and never calls the running API.
  Connection defaults match the web host's development connection string.

.PARAMETER CorpusJson
  Corpus snapshot produced by scripts/export-reference-corpus.ps1.
#>
param(
    [string]$Server = "localhost",
    [string]$Database = "StockTimeMachineDb",
    [string]$CorpusJson = "artifacts/sci005/corpus.json",
    [string]$Output = "artifacts/sci005/real"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Data

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$corpusPath = [System.IO.Path]::GetFullPath((Join-Path $root $CorpusJson))
$outDir = [System.IO.Path]::GetFullPath((Join-Path $root $Output))
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$corpus = Get-Content -Raw -LiteralPath $corpusPath | ConvertFrom-Json
$articleIds = [System.Collections.Generic.HashSet[string]]::new()
$symbols = [System.Collections.Generic.HashSet[string]]::new()
$reactions = [System.Collections.Generic.List[string]]::new()
$scores = [System.Collections.Generic.List[string]]::new()
foreach ($case in $corpus) {
    [void]$symbols.Add($case.Symbol)
    $caseJson = $case.CaseJson | ConvertFrom-Json
    foreach ($thread in $caseJson.prePeakThreads) {
        foreach ($articleId in $thread.articleIds) { [void]$articleIds.Add($articleId) }
    }
    $reactions.Add("$($case.Id)|$($case.Symbol)|$($case.PeakDate)")
    if ($null -ne $caseJson.score) { $scores.Add("$($case.Symbol)|$($case.PeakDate)|$($caseJson.score.ToString([System.Globalization.CultureInfo]::InvariantCulture))") }
}

$connectionString = "Server=$Server;Database=$Database;Integrated Security=True;TrustServerCertificate=True;"
$connection = New-Object System.Data.SqlClient.SqlConnection $connectionString

function New-InCommand([string]$sql, [string[]]$values) {
    $command = $connection.CreateCommand()
    $names = @()
    for ($i = 0; $i -lt $values.Count; $i++) {
        $name = "@p$i"
        $names += $name
        [void]$command.Parameters.AddWithValue($name, $values[$i])
    }
    $command.CommandText = $sql -f ($names -join ",")
    $command.CommandTimeout = 120
    return $command
}

$manifest = [ordered]@{ exportedAtUtc = (Get-Date).ToUniversalTime().ToString("o"); corpus = $CorpusJson }
try {
    $connection.Open()

    # ---- embeddings.txt ------------------------------------------------
    $ids = @($articleIds) | Sort-Object
    $command = New-InCommand (
        "SELECT a.ArticleId, n.CompanySymbol, a.VectorJson " +
        "FROM ArticleEmbeddings a JOIN NewsArticles n ON n.Id = a.ArticleId " +
        "WHERE a.ArticleId IN ({0}) ORDER BY n.CompanySymbol, a.ArticleId") $ids
    $reader = $command.ExecuteReader()
    $embeddingLines = [System.Collections.Generic.List[string]]::new()
    $embeddingSymbols = [System.Collections.Generic.HashSet[string]]::new()
    while ($reader.Read()) {
        $embeddingLines.Add("$($reader.GetString(0))|$($reader.GetString(1))|$($reader.GetString(2))")
        [void]$embeddingSymbols.Add($reader.GetString(1))
    }
    $reader.Close()
    [System.IO.File]::WriteAllLines((Join-Path $outDir "embeddings.txt"), $embeddingLines, (New-Object System.Text.UTF8Encoding($false)))
    $manifest.embeddings = [ordered]@{ rows = $embeddingLines.Count; requestedArticles = $ids.Count; symbols = @($embeddingSymbols) | Sort-Object }

    # ---- prices.csv ----------------------------------------------------
    $symbolList = @($symbols) | Sort-Object
    $command = New-InCommand (
        "SELECT CompanySymbol, CONVERT(varchar(10), [Date], 23), [Close] FROM PricePoints " +
        "WHERE CompanySymbol IN ({0}) AND [Close] IS NOT NULL ORDER BY CompanySymbol, [Date]") $symbolList
    $reader = $command.ExecuteReader()
    $priceLines = [System.Collections.Generic.List[string]]::new()
    $priceStats = @{}
    while ($reader.Read()) {
        $symbol = $reader.GetString(0)
        $date = $reader.GetString(1)
        $close = $reader.GetDecimal(2).ToString([System.Globalization.CultureInfo]::InvariantCulture)
        $priceLines.Add("$symbol|$date|$close")
        if (-not $priceStats.ContainsKey($symbol)) { $priceStats[$symbol] = [ordered]@{ rows = 0; minDate = $date; maxDate = $date } }
        $priceStats[$symbol].rows++
        if ($date -lt $priceStats[$symbol].minDate) { $priceStats[$symbol].minDate = $date }
        if ($date -gt $priceStats[$symbol].maxDate) { $priceStats[$symbol].maxDate = $date }
    }
    $reader.Close()
    [System.IO.File]::WriteAllLines((Join-Path $outDir "prices.csv"), $priceLines, (New-Object System.Text.UTF8Encoding($false)))
    $manifest.prices = [ordered]@{ rows = $priceLines.Count; bySymbol = $priceStats }

    # ---- anchors.csv ---------------------------------------------------
    $command = New-InCommand (
        "SELECT CompanySymbol, CONVERT(varchar(10), FiledAt, 23), AccessionNumber, FormType FROM SecFilings " +
        "WHERE CompanySymbol IN ({0}) AND FiledAt IS NOT NULL ORDER BY CompanySymbol, FiledAt, AccessionNumber") $symbolList
    $reader = $command.ExecuteReader()
    $anchorLines = [System.Collections.Generic.List[string]]::new()
    $anchorStats = @{}
    while ($reader.Read()) {
        $symbol = $reader.GetString(0)
        $anchorLines.Add("$symbol|$($reader.GetString(1))|SecFiling|$($reader.GetString(2))")
        if (-not $anchorStats.ContainsKey($symbol)) { $anchorStats[$symbol] = 0 }
        $anchorStats[$symbol]++
    }
    $reader.Close()
    [System.IO.File]::WriteAllLines((Join-Path $outDir "anchors.csv"), $anchorLines, (New-Object System.Text.UTF8Encoding($false)))
    $manifest.anchors = [ordered]@{ rows = $anchorLines.Count; bySymbol = $anchorStats }

    # ---- reactions.csv / scores.csv -----------------------------------
    [System.IO.File]::WriteAllLines((Join-Path $outDir "reactions.csv"), $reactions, (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllLines((Join-Path $outDir "scores.csv"), $scores, (New-Object System.Text.UTF8Encoding($false)))
    $manifest.reactions = $reactions.Count
    $manifest.scores = $scores.Count
}
finally {
    $connection.Close()
}

[System.IO.File]::WriteAllText(
    (Join-Path $outDir "manifest.json"),
    ($manifest | ConvertTo-Json -Depth 8),
    (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Exported real-data corpus to $outDir (read-only)."
