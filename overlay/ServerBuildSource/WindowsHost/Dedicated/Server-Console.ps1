$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
$typedCommand = @($args | ForEach-Object { [string]$_ })

function Show-Commands {
    Write-Host @'
players [关键词]                 查玩家和 UID
player <UID或账号>               查等级、经验和余额
items <中文名或物品ID>           查物品 ID
give <UID或账号> <物品ID> <数量> 发放物品
level <UID或账号> <目标等级>     提升玩家等级
currency <UID或账号> gold|cash <增减量> 增减金币或钻石
audit <UID或账号>                查该玩家最近的管理员修改
invite [UID或账号]               签发连接凭据，可绑定已有存档
revoke <UID或账号>               撤销连接凭据及已登录会话
status                           查看连接数和运行状态
save                             立即同步玩家存档
stop                             保存并停止服务端
restart                          保存并重启服务端
help                             显示用法
exit                             退出管理窗口
'@
}

function Invoke-ServerCommand([string[]]$Words) {
    $verb = $Words[0].ToLowerInvariant()
    if ($verb -eq 'help') { Show-Commands; return }
    $config = Get-Content (Join-Path $base 'server.json') -Raw | ConvertFrom-Json
    $keyFile = Join-Path $base 'ServerData/admin-key.txt'
    if (-not (Test-Path -LiteralPath $keyFile)) { throw '请先用 Start-Server.cmd 开服。' }
    $headers = @{ 'X-Bnsm-Admin' = (Get-Content -LiteralPath $keyFile -Raw).Trim() }
    $endpoint = "http://127.0.0.1:$($config.adminPort)"
    $expected = 0
    if ($verb -in @('stop', 'restart')) {
        $status = Invoke-RestMethod "$endpoint/health" -TimeoutSec 5
        $expected = $status.processId
    }
    $body = @{ id = [guid]::NewGuid().ToString(); arguments = $Words; expectedProcess = $expected }
    $result = Invoke-RestMethod "$endpoint/admin/command" -Method Post -Headers $headers -TimeoutSec 25 -ContentType 'application/json; charset=utf-8' -Body ($body | ConvertTo-Json -Compress)
    if (-not $result.ok) { throw $result.message }
    switch ($verb) {
        'players' { $result.players | Format-Table uid, nickname, account, level }
        'player' { $result.player | Format-List uid, nickname, account, level, exp, gold, cash }
        'items' {
            if (-not $result.items) { Write-Host '未找到对应物品。' }
            else { $result.items | Format-Table id, name, type -AutoSize }
            if ($result.truncated) { Write-Host '仅显示前 50 条，请输入更完整的名称。' }
        }
        'audit' { $result.history | Format-Table command, before, after, time }
        'invite' {
            $identity = Invoke-RestMethod "$endpoint/health" -TimeoutSec 5
            Write-Host $result.message
            Write-Host "UID $($result.uid)  账号 $($result.account)"
            Write-Host "连接凭据 $($result.account):$($result.credential)"
            Write-Host "证书 SHA-256 $($identity.certificateSha256)"
        }
        'status' { $result | Format-List status, processId, connections, players, residents, directoryPort }
        'stop' {
            Write-Host $result.message
            $process = Get-Process -Id $expected -ErrorAction SilentlyContinue
            if ($process) { $process | Wait-Process -Timeout 30 -ErrorAction Stop }
            Write-Host '服务端已停止。'
        }
        'restart' {
            Write-Host $result.message
            $deadline = [DateTime]::UtcNow.AddSeconds(40)
            while ([DateTime]::UtcNow -lt $deadline) {
                Start-Sleep -Milliseconds 400
                try { $next = Invoke-RestMethod "$endpoint/health" -TimeoutSec 2 }
                catch { continue }
                if ($next.dedicated -and $next.status -eq 'ready' -and $next.processId -ne $expected) {
                    Write-Host "服务端已重启，进程 $($next.processId)。"
                    return
                }
            }
            throw '等待重启超时，请查看开服窗口。'
        }
        default {
            if ($result.receipt) {
                $receipt = $result.receipt
                Write-Host "$($receipt.command)  $($receipt.before) → $($receipt.after)（已保存）"
            } else { Write-Host $result.message }
        }
    }
}

if ($typedCommand.Count -gt 0) {
    try { Invoke-ServerCommand $typedCommand }
    catch { Write-Host $_.Exception.Message -ForegroundColor Yellow; exit 1 }
    exit 0
}

Show-Commands
while ($true) {
    $line = Read-Host 'server'
    if ($null -eq $line) { return }
    $words = @([regex]::Matches($line, '"[^"]*"|\S+') | ForEach-Object { $_.Value.Trim('"') })
    if (-not $words) { continue }
    if ($words[0] -eq 'exit') { return }
    try { Invoke-ServerCommand $words }
    catch { Write-Host $_.Exception.Message -ForegroundColor Yellow }
}
