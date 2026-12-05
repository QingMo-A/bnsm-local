$ErrorActionPreference = 'Stop'
$launcherPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Start-LocalGame.ps1'))
if (-not (Test-Path -LiteralPath $launcherPath -PathType Leaf)) { throw '请把运行补丁解压到现有游戏目录后再运行。' }
$launcherText = [IO.File]::ReadAllText($launcherPath).Replace("`r`r`n", "`r`n")
if ($launcherText -notmatch '(?m)^\s*\$env:BNSM_MOD_ROOT\s*=') {
    $rootLine = '$SaveRoot=[IO.Path]::GetFullPath($SaveRoot)'
    $restoreLine = '$env:BNSM_CONTENT_SELECTION=$previousContentSelection'
    if (-not $launcherText.Contains($rootLine) -or -not $launcherText.Contains($restoreLine)) {
        throw '启动脚本格式不同，尚未修改。请保留当前存档目录并手动配置 BNSM_MOD_ROOT。'
    }
    $launcherText = $launcherText.Replace($rootLine, $rootLine + "`r`n" + '$previousModRoot=$env:BNSM_MOD_ROOT' + "`r`n" + '$env:BNSM_MOD_ROOT=$SaveRoot')
    $launcherText = $launcherText.Replace($restoreLine, $restoreLine + "`r`n" + '    $env:BNSM_MOD_ROOT=$previousModRoot')
    $parseTokens = $null
    $parseErrors = $null
    [void][Management.Automation.Language.Parser]::ParseInput($launcherText, [ref]$parseTokens, [ref]$parseErrors)
    if ($parseErrors.Count -gt 0) { throw '启动脚本校验失败，尚未写入。' }
    [IO.File]::WriteAllText($launcherPath, $launcherText, [Text.UTF8Encoding]::new($true))
}
Write-Host '模组运行环境已更新。原来的存档目录保持不变，请重新启动游戏。'
