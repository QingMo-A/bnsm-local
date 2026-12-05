$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$config = Get-Content (Join-Path $root 'server.json') -Raw | ConvertFrom-Json
$address = [string]$config.address
if (-not $address -and -not $config.tlsCertificate -and $config.allowLegacyLan -ne $true) {
    $address = '127.0.0.1'
}
if (-not $address) {
    $route = Get-NetIPConfiguration | Where-Object {
        $_.IPv4DefaultGateway -and $_.IPv4Address -and $_.NetAdapter.Status -eq 'Up'
    } | Select-Object -First 1
    $address = $route.IPv4Address | Select-Object -First 1 -ExpandProperty IPAddress
    if (-not $address) { $address = '127.0.0.1' }
}
$ip = [System.Net.IPAddress]::None
if (-not [System.Net.IPAddress]::TryParse($address, [ref]$ip) -or
    $ip.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork -or
    $ip.Equals([System.Net.IPAddress]::Any)) {
    throw '请在 server.json 的 address 中填写本机的 IPv4 地址。'
}
$ports = @($config.directoryPort, $config.loginPort, $config.gamePort, $config.adminPort)
if (@($ports | Where-Object { $_ -isnot [int] -and $_ -isnot [long] -or $_ -lt 1 -or $_ -gt 65535 }).Count -gt 0 -or
    ($ports | Sort-Object -Unique).Count -ne 4) {
    throw 'server.json 中的四个端口必须是互不相同的 1–65535 整数。'
}
Write-Host "游戏连接地址 $address，目录端口 $($config.directoryPort)"
Write-Host "登录端口 $($config.loginPort)，战斗端口 $($config.gamePort)"
Write-Host '客户端请选择外部服务端，关闭「使用本地服务端」。'
Write-Host '在本机打开 Server-Console.cmd 输入管理指令。'

$arguments = @(
    '--dedicated', '--supervised', '--content-root', $root, '--save-root', (Join-Path $root 'ServerData'),
    '--listen-address', $address, '--advertised-address', $address,
    '--directory-port', $config.directoryPort, '--login-port', $config.loginPort,
    '--game-port', $config.gamePort, '--debug-port', $config.adminPort
)
if ($config.tlsCertificate) {
    $certificate = [string]$config.tlsCertificate
    if (-not [IO.Path]::IsPathRooted($certificate)) { $certificate = Join-Path $root $certificate }
    $arguments += @('--tls-certificate', $certificate)
    if ($config.tlsPasswordFile) {
        $passwordFile = [string]$config.tlsPasswordFile
        if (-not [IO.Path]::IsPathRooted($passwordFile)) { $passwordFile = Join-Path $root $passwordFile }
        $arguments += @('--tls-password-file', $passwordFile)
    }
} elseif ($config.allowLegacyLan -eq $true) {
    $arguments += '--allow-legacy-lan'
}
do {
    & (Join-Path $root 'Server/Bnsm.LocalServer.exe') @arguments
    $serverExitCode = $LASTEXITCODE
    if ($serverExitCode -eq 75) { Write-Host '存档已保存，正在启动新进程。' }
} while ($serverExitCode -eq 75)
exit $serverExitCode
