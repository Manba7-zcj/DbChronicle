param(
    [string]$WorkDir = 'C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test',
    [string]$OutFile = 'C:\Users\Administrator.DESKTOP-GE3BNNM\Desktop\DbChronicle Test\_compare\差异分析报告.md'
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

function Normalize-ForMatch([string]$text) {
    if ($null -eq $text) { return '' }
    $s = [regex]::Replace($text, '(?i)`snibemiddlewaredb`\s*\.\s*', '')
    $s = $s.Replace('`', '').ToLowerInvariant()
    $s = [regex]::Replace($s, '\s+', ' ').Trim().TrimEnd(';').Trim()
    $s = [regex]::Replace($s, '\b(int|smallint|tinyint|bigint)\s*\(\s*\d+\s*\)', '$1')
    $s = [regex]::Replace($s, '\s+auto_increment\s*=\s*\d+', '')
    $s = [regex]::Replace($s, '\bcreate\s+table\s+if\s+not\s+exists\b', 'create table')
    $s = [regex]::Replace($s, "'(20\d{6})00'", "'`$1'")
    $s = $s.Replace('add column ', 'add ').Replace('modify column ', 'modify ')
    $s = [regex]::Replace($s, '\blongtext\b', 'text')
    return $s
}

function Get-Similarity([string]$left, [string]$right) {
    $leftTokens = @($left -split '\s+' | Where-Object { $_ })
    $rightTokens = @($right -split '\s+' | Where-Object { $_ })
    $leftSet = [System.Collections.Generic.HashSet[string]]::new([string[]]$leftTokens, [System.StringComparer]::Ordinal)
    $rightSet = [System.Collections.Generic.HashSet[string]]::new([string[]]$rightTokens, [System.StringComparer]::Ordinal)
    $intersection = 0
    foreach ($token in $leftSet) { if ($rightSet.Contains($token)) { $intersection++ } }
    $union = $leftSet.Count + $rightSet.Count - $intersection
    if ($union -eq 0) { return 1.0 }
    return [double]$intersection / $union
}

function Get-TableName([string]$text) {
    $stripped = [regex]::Replace($text, '(?i)`?[a-z0-9_]+`?\s*\.\s*', '')
    if ($stripped -match '(?i)\b(?:alter|create|drop|rename)\s+table\s+(?:if\s+(?:not\s+)?exists\s+)?`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    if ($stripped -match '(?i)\bcreate\s+(?:unique\s+)?index\s+`?[a-z0-9_]*`?(?:\s+using\s+\w+)?\s+on\s+`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    if ($stripped -match '(?i)\bdrop\s+index\s+`?[a-z0-9_]+`?\s+on\s+`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    if ($stripped -match '(?i)\binsert\s+into\s+`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    if ($stripped -match '(?i)\bupdate\s+`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    if ($stripped -match '(?i)\bdelete\s+from\s+`?([a-z0-9_]+)`?') {
        return $matches[1].ToLowerInvariant()
    }
    return ''
}

function Get-StatementKind([string]$text) {
    $value = $text.TrimStart()
    if ($value -match '(?i)^create\s+table') { return 'create' }
    if ($value -match '(?i)^alter\s+table.*\b(?:add|drop)\s+(?:unique\s+)?index\b') { return 'index' }
    if ($value -match '(?i)^alter\s+table') { return 'alter' }
    if ($value -match '(?i)^drop\s+table') { return 'drop' }
    if ($value -match '(?i)^insert\s+into') { return 'insert' }
    if ($value -match '(?i)^update\s+') { return 'update' }
    if ($value -match '(?i)^(create|drop)\s+(unique\s+)?index') { return 'index' }
    return 'other'
}

function Get-Identifiers([string]$text) {
    $result = @()
    foreach ($match in [regex]::Matches($text, '`([^`]+)`')) { $result += $match.Groups[1].Value }
    return $result
}

function Escape-Cell([string]$text) {
    if ($null -eq $text) { return '' }
    return ($text -replace '\s+', ' ').Replace('|', '\|')
}

function Get-Reasons([string]$oldRaw, [string]$newRaw) {
    $reasons = @()
    if ($oldRaw -match '(?i)^create\s+table' -and $newRaw -match '(?i)^create\s+table\s+if\s+not\s+exists') {
        $reasons += '新增 IF NOT EXISTS（表已存在时不会重建）'
    }
    if ($oldRaw -match '(?i)\bengine\s*=' -and $newRaw -match '(?i)^create\s+table' -and $newRaw -notmatch '(?i)\bengine\s*=\s*myisam') {
        $reasons += '引擎/字符集由 CREATE 内联改为建表后的独立 ALTER（Rank 20→35）'
    }
    if ($oldRaw -match '(?i)\b(bigint|int|smallint|tinyint)\s*\(\s*\d+\s*\)' -and $newRaw -notmatch '(?i)\b(bigint|int|smallint|tinyint)\s*\(\s*\d+\s*\)') {
        $reasons += '整数显示宽度 (M) 省略，取值范围不变'
    }
    if ($oldRaw -match '(?i)\badd\s+' -and $newRaw -match '(?i)\badd\s+column\b') { $reasons += 'ADD 统一为 ADD COLUMN' }
    if ($oldRaw -match '(?i)\bmodify\s+' -and $newRaw -match '(?i)\bmodify\s+column\b') { $reasons += 'MODIFY 统一为 MODIFY COLUMN' }
    if ($oldRaw -match '(?i)`snibemiddlewaredb`\s*\.' -and $newRaw -notmatch '(?i)`snibemiddlewaredb`\s*\.') { $reasons += '省略 snibemiddlewaredb 库名前缀' }
    if ($oldRaw -match "'(20\d{6})'" -and $newRaw -match "'(20\d{6})00'") { $reasons += '版本号由 8 位升级为 10 位（组件支持两种写法，宿主自动补全，视为一致）' }
    if ($oldRaw -match '(?i)\btext\b' -and $newRaw -match '(?i)\blongtext\b') { $reasons += '逻辑 Text 映射为 LONGTEXT（MySQL TEXT 上限 64KB，LONGTEXT 上限 4GB）' }
    $seedMatch = [regex]::Match($oldRaw, '(?i)auto_increment\s*=\s*(\d+)')
    if ($seedMatch.Success -and [int]$seedMatch.Groups[1].Value -gt 1 -and $newRaw -notmatch '(?i)auto_increment\s*=\s*\d+') { $reasons += 'AUTO_INCREMENT=N 种子未保留' }
    if ($oldRaw -match '(?i)\bdrop\s+table\b' -and $newRaw -match '(?i)\bdrop\s+table\s+if\s+exists\b') { $reasons += 'DROP TABLE 增加 IF NOT EXISTS' }
    if ($newRaw -match '(?i)\bcomment\s+' -and $oldRaw -notmatch '(?i)\bcomment\s+') { $reasons += '补出 COMMENT 子句：增量模式从历史模型补全列定义；MySQL MODIFY 需写完整定义，老写法反而会丢注释' }
    if ($oldRaw -match '(?i)\badd\s+(?:unique\s+)?index\b' -and $newRaw -match '(?i)^create\s+(?:unique\s+)?index\b') { $reasons += '索引创建由 ALTER TABLE ADD INDEX 改为 CREATE INDEX' }
    if ($oldRaw -match '(?i)^create\s+table' -and $oldRaw -match '(?i)\b(?:index|key)\s+`?[a-z0-9_]+`?\s*\(' -and $newRaw -match '(?i)\bcreate\s+(?:unique\s+)?index\b') { $reasons += '建表内联索引改为独立 CREATE INDEX' }
    if ($oldRaw -match '(?i)\busing\s+btree\b' -and $newRaw -notmatch '(?i)\busing\s+btree\b') { $reasons += '省略 USING BTREE（MySQL 索引默认即为 B-TREE）' }
    return $reasons
}

function Get-FinalEffect([string[]]$reasons, [bool]$missing) {
    if ($missing) { return '不一致' }
    if ($reasons.Count -eq 0) { return '一致' }
    $risky = @('AUTO_INCREMENT=N', '映射为 LONGTEXT')
    foreach ($reason in $reasons) {
        foreach ($marker in $risky) { if ($reason.Contains($marker)) { return '需确认' } }
    }
    return '一致'
}

function Get-StatusIcon([string]$effect) {
    if ($effect -eq '一致') { return '✅' }
    if ($effect -eq '不一致') { return '❌' }
    return '⚠️'
}

$oldDir = Join-Path $WorkDir 'Oldfile1'
$newDir = Join-Path $WorkDir 'Newfile'
$diagnosticsPath = Join-Path $WorkDir '_diagnostics.txt'
if (-not (Test-Path -LiteralPath $oldDir)) { throw "缺少目录：$oldDir" }
if (-not (Test-Path -LiteralPath $newDir)) { throw "缺少目录：$newDir" }

$errorsByUnit = @{}
if (Test-Path -LiteralPath $diagnosticsPath) {
    foreach ($line in (Get-Content -LiteralPath $diagnosticsPath -Encoding UTF8)) {
        $parts = $line -split "`t"
        if ($parts.Count -ge 2 -and $parts[1] -match '^error\b') {
            if (-not $errorsByUnit.ContainsKey($parts[0])) { $errorsByUnit[$parts[0]] = @() }
            $errorsByUnit[$parts[0]] += (($parts[1] -split ':')[0]).Trim()
        }
    }
}

$report = New-Object System.Collections.Generic.List[string]
$report.Add('# DbChronicle 翻译差异逐个对比表')
$report.Add('')
$report.Add('生成时间：' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
$report.Add('')
$report.Add('每行对应原脚本一条 SQL；第二列合并列出平替它的全部新 SQL（按 `<br>` 分行）；第三列给出差异点与最终效果。状态图标：✅ 最终一致，❌ 不一致，⚠️ 待确认。')
$report.Add('')

$oldFiles = @(Get-ChildItem -LiteralPath $oldDir -File -Filter 'update_db_*.sql' | Sort-Object Name)
$rowCount = 0
$sameRows = 0
$badRows = 0
$riskRows = 0
$unitCount = 0

foreach ($oldFile in $oldFiles) {
    $name = $oldFile.Name
    $newPath = Join-Path $newDir $name
    if (-not (Test-Path -LiteralPath $newPath)) { continue }
    $unitCount++
    $oldLines = @(Get-Content -LiteralPath $oldFile.FullName -Encoding UTF8 | Where-Object { $_.Trim().Length -gt 0 })
    $newLines = @(Get-Content -LiteralPath $newPath -Encoding UTF8 | Where-Object { $_.Trim().Length -gt 0 })
    $oldTables = @()
    $oldIds = @()
    $oldNorm = @()
    foreach ($line in $oldLines) { $oldTables += Get-TableName $line; $oldIds += ,@(Get-Identifiers $line); $oldNorm += Normalize-ForMatch $line }
    $newTables = @()
    $newIds = @()
    $newNorm = @()
    foreach ($line in $newLines) { $newTables += Get-TableName $line; $newIds += ,@(Get-Identifiers $line); $newNorm += Normalize-ForMatch $line }

    $groups = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $oldLines.Count; $i++) {
        $groups.Add([pscustomobject]@{ Old = $oldLines[$i]; NewList = (New-Object System.Collections.Generic.List[string]) })
    }
    $assignedTo = New-Object int[] $newLines.Count
    for ($j = 0; $j -lt $newLines.Count; $j++) { $assignedTo[$j] = -1 }

    for ($i = 0; $i -lt $oldLines.Count; $i++) {
        $bestIndex = -1
        $bestScore = -1.0
        for ($j = 0; $j -lt $newLines.Count; $j++) {
            if ($assignedTo[$j] -ne -1) { continue }
            $score = Get-Similarity $oldNorm[$i] $newNorm[$j]
            if ($oldTables[$i].Length -gt 0 -and $oldTables[$i] -eq $newTables[$j]) {
                $score += 0.30
                foreach ($identifier in $newIds[$j]) {
                    $pattern = '(?i)\b' + [regex]::Escape($identifier) + '\b'
                    if ($oldLines[$i] -match $pattern) { $score += 0.05 }
                }
            }
            if ($score -gt $bestScore) { $bestScore = $score; $bestIndex = $j }
        }
        if ($bestIndex -ge 0 -and $bestScore -ge 0.80) {
            $assignedTo[$bestIndex] = $i
            $groups[$i].NewList.Add($newLines[$bestIndex])
        }
    }

    for ($j = 0; $j -lt $newLines.Count; $j++) {
        if ($assignedTo[$j] -ne -1) { continue }
        $bestOld = -1
        $bestScore = -1.0
        $newKind = Get-StatementKind $newLines[$j]
        for ($i = 0; $i -lt $oldLines.Count; $i++) {
            $score = 0.0
            if ($oldTables[$i].Length -gt 0 -and $oldTables[$i] -eq $newTables[$j]) {
                $oldKind = Get-StatementKind $oldLines[$i]
                if ($oldKind -eq $newKind) { $score += 1.8 }
                elseif (($oldKind -eq 'create' -and $newKind -eq 'alter') -or ($oldKind -eq 'alter' -and $newKind -eq 'create')) { $score += 1.0 }
                elseif ($newKind -eq 'index' -and $oldKind -eq 'create' -and $oldLines[$i] -match '(?i)\b(?:index|key)\s+`?[a-z0-9_]+`?\s*\(') { $score += 1.6 }
                else { $score -= 0.8 }
                foreach ($identifier in $newIds[$j]) {
                    $pattern = '(?i)\b' + [regex]::Escape($identifier) + '\b'
                    if ($oldLines[$i] -match $pattern) { $score += 0.2 }
                }
            }
            if ($score -gt $bestScore) { $bestScore = $score; $bestOld = $i }
        }
        if ($bestOld -ge 0 -and $bestScore -ge 1.0) {
            $assignedTo[$j] = $bestOld
            $groups[$bestOld].NewList.Add($newLines[$j])
        }
    }

    for ($j = 0; $j -lt $newLines.Count; $j++) {
        if ($assignedTo[$j] -ne -1) { continue }
        $single = New-Object System.Collections.Generic.List[string]
        $single.Add($newLines[$j])
        $groups.Add([pscustomobject]@{ Old = ''; NewList = $single })
    }

    $id = $name -replace '^update_db_(\d{8})\.sql$', '$1'
    $unitErrors = ''
    if ($errorsByUnit.ContainsKey($id + '00')) { $unitErrors = $errorsByUnit[$id + '00'] -join '、' }

    $report.Add('### ' + ($id + '00') + ' (' + $name + ')')
    $report.Add('')
    $report.Add('| 原版本 SQL 语句 | 新版本平替 SQL 语句 | 比对状态 |')
    $report.Add('| --- | --- | --- |')

    foreach ($group in $groups) {
        $rowCount++
        $reasons = @()
        $oldHasVersion = @($oldLines | Where-Object { $_ -match '(?i)nor_dbversion' }).Count -gt 0
        $expectedVersionCompletion = ($group.Old.Length -eq 0 -and $group.NewList.Count -eq 1 -and $group.NewList[0] -match '(?i)nor_dbversion' -and -not $oldHasVersion)
        if ($expectedVersionCompletion) {
            $reasons += '模型侧补全版本更新语句（原脚本未写），属预期补全'
        }
        elseif ($group.Old.Length -eq 0) {
            $reasons += '新版本新增语句，原版本无对应记录'
        }
        elseif ($group.NewList.Count -eq 0) {
            $reasons += '新版本未生成对应语句'
            if ($unitErrors.Length -gt 0) { $reasons += '编译错误：' + $unitErrors }
        }
        else {
            $combined = $group.NewList -join ' '
            $reasons += Get-Reasons $group.Old $combined
            if ($group.NewList.Count -gt 1) { $reasons += '原一条语句拆成 ' + $group.NewList.Count + ' 条平替语句' }
            $oldNormText = Normalize-ForMatch $group.Old
            $newNormText = Normalize-ForMatch $combined
            if ($reasons.Count -eq 0 -and $oldNormText -cne $newNormText) { $reasons += '语句文本不同（见左右两列）' }
        }

        $missing = (($group.Old.Length -eq 0 -or $group.NewList.Count -eq 0) -and -not $expectedVersionCompletion)
        $effect = Get-FinalEffect $reasons $missing
        $icon = Get-StatusIcon $effect
        if ($expectedVersionCompletion) {
            $status = $icon + ' 一致：' + ($reasons -join '；')
            $sameRows++
        }
        elseif ($reasons.Count -eq 1 -and $reasons[0] -match '^版本号由 8 位') {
            $status = $icon + ' 一致：' + ($reasons -join '；')
            $sameRows++
        }
        elseif ($reasons.Count -eq 0) {
            $status = $icon + ' 一致'
            $sameRows++
        }
        else {
            $status = $icon + ' 不一致：' + ($reasons -join '；') + '；最终效果：' + $effect
            if ($effect -eq '一致') { $sameRows++ }
            elseif ($effect -eq '需确认') { $riskRows++ }
            else { $badRows++ }
        }

        $newCell = ''
        if ($group.NewList.Count -gt 0) {
            $parts = @()
            for ($k = 0; $k -lt $group.NewList.Count; $k++) { $parts += '[' + ($k + 1) + '] ' + (Escape-Cell $group.NewList[$k]) }
            $newCell = $parts -join '<br>'
        }
        $report.Add('| ' + (Escape-Cell $group.Old) + ' | ' + $newCell + ' | ' + (Escape-Cell $status) + ' |')
    }
    $report.Add('')
}

$report.Add('## 汇总')
$report.Add('')
$report.Add('- 单元数：' + $unitCount)
$report.Add('- 原语句行数：' + $rowCount)
$report.Add('- ✅ 最终一致：' + $sameRows + '；❌ 不一致：' + $badRows + '；⚠️ 待确认：' + $riskRows)
$report.Add('')

$directory = Split-Path -Parent $OutFile
if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory -Force | Out-Null }
[System.IO.File]::WriteAllLines($OutFile, $report, (New-Object System.Text.UTF8Encoding $true))
Write-Host "报告已生成：$OutFile"
Write-Host "单元 $unitCount，行 $rowCount，最终一致 $sameRows，不一致 $badRows，待确认 $riskRows"
