param(
    [string]$WorkDir = 'C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test',
    [string]$DemoProject = 'E:\1.WorkDoc\2.LearningDocs\项目文档\DbChronicle\Test\DbChronicle.LegacyTranslateDemo\DbChronicle.LegacyTranslateDemo.csproj',
    [string]$Dialect = 'mysql',
    [string]$DbVersion = '5.7',
    [string]$GeneratedDir = 'C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test\Newfile',
    [switch]$SkipTranslate
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

function Normalize-Sql([string]$text) {
    if ($null -eq $text) { return '' }
    $s = $text
    $s = [regex]::Replace($s, '(?is)/\*.*?\*/', ' ')
    $s = [regex]::Replace($s, '(?m)^\s*--.*$', ' ')
    $s = [regex]::Replace($s, '(?i)`snibemiddlewaredb`\s*\.\s*', '')
    $s = $s.Replace('`', '')
    $s = $s.ToLowerInvariant()
    $s = [regex]::Replace($s, '\s+', ' ').Trim()
    $s = $s.TrimEnd(';').Trim()
    $s = [regex]::Replace($s, '\b(int|smallint|tinyint|varchar|char)\(\d+\)', '$1')
    $s = [regex]::Replace($s, '\s+auto_increment=\d+', '')
    $s = [regex]::Replace($s, '\bcreate\s+table\s+if\s+not\s+exists\b', 'create table')
    $s = [regex]::Replace($s, "'(20\d{6})00'", "'`$1'")
    return $s
}

function Get-Similarity([string]$left, [string]$right) {
    $leftTokens = @($left -split '\s+' | Where-Object { $_ })
    $rightTokens = @($right -split '\s+' | Where-Object { $_ })
    $leftSet = [System.Collections.Generic.HashSet[string]]::new([string[]]$leftTokens, [System.StringComparer]::Ordinal)
    $rightSet = [System.Collections.Generic.HashSet[string]]::new([string[]]$rightTokens, [System.StringComparer]::Ordinal)
    $intersection = 0
    foreach ($token in $leftSet) {
        if ($rightSet.Contains($token)) { $intersection++ }
    }
    $union = $leftSet.Count + $rightSet.Count - $intersection
    if ($union -eq 0) { return 1.0 }
    return [double]$intersection / $union
}

function Convert-LegacyStatements([string]$text) {
    if ($null -eq $text) { return @() }
    $clean = [regex]::Replace($text, '(?s)/\*.*?\*/', ' ')
    $builder = New-Object System.Text.StringBuilder
    foreach ($rawLine in ($clean -replace "`r`n", "`n").Split("`n")) {
        $line = $rawLine.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith('--')) { continue }
        if ($builder.Length -gt 0) { [void]$builder.Append(' ') }
        [void]$builder.Append($line)
    }
    $flattened = [regex]::Replace($builder.ToString().Trim(), '\s{2,}', ' ')
    if ($flattened -match '(?i)\bcreate\s+(trigger|procedure|function)\b' -or $flattened -match '(?is)\bbegin\b.*\bend\b') {
        return @($flattened)
    }
    $statements = @()
    $current = New-Object System.Text.StringBuilder
    $inSingleQuote = $false
    $inBacktick = $false
    foreach ($ch in $flattened.ToCharArray()) {
        if ($ch -eq [char]39 -and -not $inBacktick) { $inSingleQuote = -not $inSingleQuote }
        elseif ($ch -eq [char]96 -and -not $inSingleQuote) { $inBacktick = -not $inBacktick }
        if ($ch -eq [char]59 -and -not $inSingleQuote -and -not $inBacktick) {
            $part = $current.ToString().Trim()
            if ($part.Length -gt 0) { $statements += $part }
            [void]$current.Clear()
        }
        else { [void]$current.Append($ch) }
    }
    $part = $current.ToString().Trim()
    if ($part.Length -gt 0) { $statements += $part }
    return $statements
}

if (-not (Test-Path -LiteralPath $WorkDir)) {
    throw "工作目录不存在：$WorkDir"
}
$logicDir = Join-Path $WorkDir 'LogicModels'
$legacyDir = Join-Path $WorkDir 'Oldfile'
$reportDir = Join-Path $WorkDir '_compare'
if (-not (Test-Path -LiteralPath $logicDir)) { throw "缺少逻辑模型目录：$logicDir" }
if (-not (Test-Path -LiteralPath $legacyDir)) { throw "缺少原始 SQL 目录：$legacyDir" }
New-Item -ItemType Directory -Path $reportDir -Force | Out-Null
New-Item -ItemType Directory -Path $GeneratedDir -Force | Out-Null

if (-not $SkipTranslate) {
    Write-Host '开始翻译变更单元...'
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & dotnet run --project $DemoProject --configuration Debug -- --input $logicDir --output $GeneratedDir --dialect $Dialect --db-version $DbVersion --name-style legacy --meta-dir $WorkDir
        $translateExitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
    if ($translateExitCode -ne 0) { throw "翻译失败，退出码 $translateExitCode" }
}

$errorsByUnit = @{}
$diagnosticsPath = Join-Path $WorkDir '_diagnostics.txt'
if (Test-Path -LiteralPath $diagnosticsPath) {
    foreach ($line in (Get-Content -LiteralPath $diagnosticsPath -Encoding UTF8)) {
        $parts = $line -split "`t"
        if ($parts.Count -ge 2 -and $parts[1] -match '^error\b') {
            if (-not $errorsByUnit.ContainsKey($parts[0])) { $errorsByUnit[$parts[0]] = @() }
            $errorsByUnit[$parts[0]] += $parts[1]
        }
    }
}

$rows = @()
$generatedFiles = @(Get-ChildItem -LiteralPath $GeneratedDir -File -Filter '*.sql' | Sort-Object Name)
foreach ($generatedFile in $generatedFiles) {
    $base = $generatedFile.BaseName
    if ($base -match '^update_db_(\d{8})$') {
        $date = $matches[1]
        $id = $date + '00'
    }
    elseif ($base -match '^(\d{10})$') {
        $id = $matches[1]
        $date = $id.Substring(0, 8)
    }
    elseif ($base -match '^(\d{10})\.' + [regex]::Escape($Dialect) + '$') {
        $id = $matches[1]
        $date = $id.Substring(0, 8)
    }
    else {
        continue
    }
    $legacyPath = Join-Path $legacyDir "update_db_$date.xml"

    if (-not (Test-Path -LiteralPath $legacyPath)) {
        $rows += [pscustomobject]@{ Id = $id; Legacy = 0; Generated = 0; Exact = 0; Near = 0; Diff = 0; Verdict = 'MISSING_LEGACY' }
        continue
    }

    [xml]$legacyXml = Get-Content -LiteralPath $legacyPath -Raw -Encoding UTF8
    $legacyStatements = @($legacyXml.SelectNodes('//sql') | ForEach-Object { $_.GetAttribute('value') })
    $generatedStatements = @(Get-Content -LiteralPath $generatedFile.FullName -Encoding UTF8 | Where-Object { $_.Trim().Length -gt 0 })

    $detail = New-Object System.Collections.Generic.List[string]
    $detail.Add("=== $id ===")
    $detail.Add("legacy=$($legacyStatements.Count) generated=$($generatedStatements.Count)")
    $exact = 0
    $near = 0
    $diff = 0
    $legacyNorm = @($legacyStatements | ForEach-Object { Normalize-Sql $_ })
    $generatedNorm = @($generatedStatements | ForEach-Object { Normalize-Sql $_ })
    $used = New-Object bool[] $generatedNorm.Count
    $matchIndex = 0

    for ($i = 0; $i -lt $legacyNorm.Count; $i++) {
        $old = $legacyNorm[$i]
        $bestIndex = -1
        $bestSimilarity = -1.0
        for ($j = 0; $j -lt $generatedNorm.Count; $j++) {
            if ($used[$j]) { continue }
            $similarity = Get-Similarity $old $generatedNorm[$j]
            if ($similarity -gt $bestSimilarity) {
                $bestSimilarity = $similarity
                $bestIndex = $j
            }
        }

        if ($bestIndex -ge 0 -and $bestSimilarity -ge 0.85) {
            $used[$bestIndex] = $true
            $new = $generatedNorm[$bestIndex]
            if ($old -ceq $new) {
                $kind = 'EXACT'
                $exact++
            }
            else {
                $kind = 'NEAR'
                $near++
            }
            $matchIndex++
            $detail.Add("[$matchIndex] $kind sim=$([Math]::Round($bestSimilarity, 2))")
            $detail.Add("  OLD: $old")
            $detail.Add("  NEW: $new")
        }
        else {
            $diff++
            $detail.Add("[$($i + 1)] ONLY_LEGACY")
            $detail.Add("  OLD: $old")
        }
    }

    for ($j = 0; $j -lt $generatedNorm.Count; $j++) {
        if ($used[$j]) { continue }
        $diff++
        $detail.Add("[$($j + 1)] ONLY_GENERATED")
        $detail.Add("  NEW: $($generatedNorm[$j])")
    }

    if ($errorsByUnit.ContainsKey($id)) {
        $detail.Add('TRANSLATION_ERRORS:')
        foreach ($error in $errorsByUnit[$id]) { $detail.Add("  $error") }
    }

    $verdict = if ($diff -gt 0) { 'DIFF' } elseif ($near -gt 0) { 'NEAR' } else { 'EXACT' }
    if ($errorsByUnit.ContainsKey($id)) { $verdict = "$verdict+ERROR" }
    $detail.Add("VERDICT: $verdict")
    [System.IO.File]::WriteAllLines((Join-Path $reportDir "$id.compare.txt"), $detail, (New-Object System.Text.UTF8Encoding $false))

    $rows += [pscustomobject]@{ Id = $id; Legacy = $legacyStatements.Count; Generated = $generatedStatements.Count; Exact = $exact; Near = $near; Diff = $diff; Verdict = $verdict }
}

$rows | Sort-Object Id | Export-Csv -LiteralPath (Join-Path $reportDir 'summary.csv') -NoTypeInformation -Encoding UTF8

$verdictCounts = $rows | Group-Object Verdict | Sort-Object Name
Write-Host ''
Write-Host '对比结果：'
foreach ($group in $verdictCounts) { Write-Host ("  {0}: {1}" -f $group.Name, $group.Count) }
Write-Host ''
Write-Host '需要优先复核的单元：'
$rows | Where-Object { $_.Verdict -ne 'EXACT' } | Sort-Object Diff -Descending | Select-Object -First 15 Id, Legacy, Generated, Exact, Near, Diff, Verdict | Format-Table -AutoSize
Write-Host "完整报告：$reportDir"

$normalizedLegacyDir = Join-Path $WorkDir 'Oldfile1'
New-Item -ItemType Directory -Path $normalizedLegacyDir -Force | Out-Null
$normalizedCount = 0
foreach ($legacyFile in @(Get-ChildItem -LiteralPath $legacyDir -File -Filter 'update_db_*.xml' | Sort-Object Name)) {
    [xml]$legacyDocument = Get-Content -LiteralPath $legacyFile.FullName -Raw -Encoding UTF8
    $lines = @()
    foreach ($statement in $legacyDocument.SelectNodes('//sql')) {
        $lines += Convert-LegacyStatements $statement.GetAttribute('value')
    }
    [System.IO.File]::WriteAllLines((Join-Path $normalizedLegacyDir ($legacyFile.BaseName + '.sql')), $lines, (New-Object System.Text.UTF8Encoding $false))
    $normalizedCount++
}
Write-Host "老 SQL 已按 Newfile 格式输出到：$normalizedLegacyDir（$normalizedCount 个文件）"
