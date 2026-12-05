param(
    [ValidateSet('', 'list', 'add', 'configure')][string]$Action = '',
    [int]$Count = 1,
    [ValidateSet('mixed', 'casual', 'regular', 'expert', 'legend')][string]$Strength = 'mixed',
    [uint32]$Uid = 0,
    [ValidateSet('balanced', 'burst', 'control', 'sustain', 'counter')][string]$Style = 'balanced'
)

$ErrorActionPreference = 'Stop'
$config = Get-Content (Join-Path $PSScriptRoot 'server.json') -Raw | ConvertFrom-Json
$keyPath = Join-Path $PSScriptRoot 'ServerData/admin-key.txt'
if (-not (Test-Path -LiteralPath $keyPath)) { throw '请先运行 Start-Server.cmd。' }
$headers = @{ 'X-Bnsm-Admin' = (Get-Content -LiteralPath $keyPath -Raw).Trim() }
$url = "http://127.0.0.1:$($config.adminPort)/admin/bots"

if (-not $Action) {
    $initial = Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 8
    Write-Host "当前有 $($initial.count) 个手动添加的居民。"
    $initial.bots | Format-Table uid, name, level, strength, style
    $choice = Read-Host '输入 1 添加，2 调整现有居民，按回车退出'
    if ($choice -eq '1') {
        $Action = 'add'
        [int]$Count = Read-Host '要添加多少个'
    } elseif ($choice -eq '2') {
        $Action = 'configure'
        [uint32]$Uid = Read-Host '输入居民 UID'
        $Style = Read-Host '流派 balanced / burst / control / sustain / counter'
    } else { return }
    $selected = Read-Host '强度 casual / regular / expert / legend'
    if ($selected) { $Strength = $selected } elseif ($Action -eq 'configure') { $Strength = 'regular' }
}

$result = if ($Action -eq 'list') {
    Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 8
} else {
    $operation = if ($Action -eq 'add') { 'generate' } else { 'configure' }
    $body = if ($Action -eq 'add') { @{ count = $Count; strength = $Strength } } else {
        @{ botUid = $Uid; strength = $Strength; style = $Style }
    }
    Invoke-RestMethod -Uri "$url/$operation" -Method Post -Headers $headers -TimeoutSec 25 -ContentType 'application/json' -Body ($body | ConvertTo-Json -Compress)
}
if (-not $result.ok) { throw $result.error }
Write-Host "居民总数 $($result.count)。PvP 只匹配真人存档。"
$result.bots | Format-Table uid, name, level, strength, style
