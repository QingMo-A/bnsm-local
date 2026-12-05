param([string]$Client, [switch]$Probe, [switch]$HeadlessTest, [string]$SaveRoot, [switch]$GameplayTest, [switch]$ServerSettings, [string]$ConnectionFile)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LocalRuntime.ps1')
. (Join-Path $PSScriptRoot 'ServerConnection.ps1')
if (-not $SaveRoot) {
    if ($env:BNSM_SAVE_ROOT) { $SaveRoot=$env:BNSM_SAVE_ROOT }
    elseif ($HeadlessTest -or $GameplayTest) { $SaveRoot=Join-Path $PSScriptRoot ('verification\startup-save-'+(Get-Date -Format 'yyyyMMdd-HHmmssfff')) }
    else { $SaveRoot=Join-Path $env:LOCALAPPDATA 'BnsmLocalGame' }
}
$SaveRoot=[IO.Path]::GetFullPath($SaveRoot)
if (-not $ConnectionFile) {
    $ConnectionFile=if ($HeadlessTest -or $GameplayTest) { Join-Path $SaveRoot 'connection.json' }
        else { Join-Path $env:LOCALAPPDATA 'BnsmLocalGameLauncher\connection.json' }
}
$ConnectionFile=[IO.Path]::GetFullPath($ConnectionFile)
if ($ServerSettings -and -not (Show-BnsmConnectionSettings $ConnectionFile)) { return }
$connection=Read-BnsmConnection $ConnectionFile
$workspaceFile = Join-Path $PSScriptRoot 'LocalWorkspace.json'
$workspaceSettings = if (Test-Path -LiteralPath $workspaceFile) {
    Get-Content -LiteralPath $workspaceFile -Raw | ConvertFrom-Json
}
if (-not $Client) {
    if ($workspaceSettings) { $Client = $workspaceSettings.clientPath }
    if ($Client -and -not [IO.Path]::IsPathRooted($Client)) { $Client=Join-Path $PSScriptRoot $Client }
    if (-not $Client -or -not (Test-Path -LiteralPath $Client)) { $Client = Join-Path $PSScriptRoot 'UnityRebuilt\WindowsBuild-Latest\BnsmLocal.exe' }
}
if (-not (Test-Path -LiteralPath $Client)) { throw "Windows client is not built yet: $Client" }
$serverExe = Join-Path $PSScriptRoot 'LocalServer\WindowsLatest\Bnsm.LocalServer.exe'
if ($workspaceSettings) {
    $configuredServer=$workspaceSettings.serverPath
    if($configuredServer) {$serverExe=if([IO.Path]::IsPathRooted($configuredServer)){$configuredServer}else{Join-Path $PSScriptRoot $configuredServer}}
}
if ($connection.useLocal) {
    if (-not (Test-Path -LiteralPath $serverExe)) { throw "Local server is not built yet: $serverExe" }
    $runtimeInfo=Test-BnsmRuntime $serverExe
}
$logs = Join-Path $PSScriptRoot 'evidence'
New-Item -ItemType Directory -Path $logs -Force | Out-Null
function Get-NormalizedPath([string]$Path) {
    return [IO.Path]::GetFullPath($Path).TrimEnd('\')
}
$clientPaths = @((Get-NormalizedPath $Client))
$clientRoots = @((Get-NormalizedPath (Split-Path -Parent (Split-Path -Parent $Client))))
if ($workspaceSettings) {
    foreach ($previousClient in @($workspaceSettings.retiredClientPaths)) {
        if ($previousClient) {
            $clientPaths += Get-NormalizedPath $previousClient
            $clientRoots += Get-NormalizedPath (Split-Path -Parent (Split-Path -Parent $previousClient))
        }
    }
}
$serverPaths = @((Get-NormalizedPath $serverExe))
$serverRoots = @((Get-NormalizedPath (Split-Path -Parent (Split-Path -Parent $serverExe))))
$recoveryRoots = @($PSScriptRoot)
$rootItem = Get-Item -LiteralPath $PSScriptRoot
if ($rootItem.Target) { $recoveryRoots += @($rootItem.Target) }
foreach ($recoveryRoot in $recoveryRoots) {
    $clientRoots += Get-NormalizedPath (Join-Path $recoveryRoot 'UnityRebuilt')
    $serverRoots += Get-NormalizedPath (Join-Path $recoveryRoot 'LocalServer')
}
function Test-RecoveredProcessPath([string]$Path, [switch]$Server) {
    if (-not $Path) { return $false }
    $fullPath = Get-NormalizedPath $Path
    if ($Server) {
        if ($serverPaths -contains $fullPath) { return $true }
        foreach ($folder in $serverRoots) {
            if ($fullPath.StartsWith($folder + '\', [StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($fullPath) -ieq 'Bnsm.LocalServer.exe') { return $true }
        }
    } else {
        if ($clientPaths -contains $fullPath) { return $true }
        foreach ($folder in $clientRoots) {
            if ($fullPath.StartsWith($folder + '\', [StringComparison]::OrdinalIgnoreCase)) {
                $relative = $fullPath.Substring($folder.Length + 1)
                if ($relative -match '^WindowsBuild(?:-[^\\]+)?\\BnsmLocal\.exe$') { return $true }
            }
        }
    }
    return $false
}
function Stop-RecoveredInstances([switch]$Server) {
    foreach ($instance in @(Get-CimInstance Win32_Process)) {
        if (-not (Test-RecoveredProcessPath $instance.ExecutablePath -Server:$Server)) { continue }
        # Isolated diagnostics use their own ports/saves and are independent of the game launcher.
        if ($instance.CommandLine -match '-bnsm-test-directory-port=|--[\w-]*test\b|--[\w-]*fixture\b') { continue }
        $old = Get-Process -Id $instance.ProcessId -ErrorAction SilentlyContinue
        if (-not $old) { continue }
        try {
            if ($old.HasExited) { continue }
            if (-not $Server) {
                $marker = Join-Path $logs ('local-game-replaced-' + $old.Id + '.txt')
                [IO.File]::WriteAllText($marker, $old.StartTime.ToUniversalTime().Ticks.ToString())
                Write-Host ('Closing previous local client: ' + $old.Id)
                if ($old.CloseMainWindow() -and $old.WaitForExit(10000)) { continue }
            } else { Write-Host ('Restarting local server: ' + $old.Id) }
            if (-not $old.HasExited) { Stop-Process -Id $old.Id -Force -ErrorAction Stop }
            if (-not $old.WaitForExit(5000)) { throw ('Process did not exit: ' + $old.Id) }
        } catch {
            if (-not $old.HasExited) { throw }
        } finally { $old.Dispose() }
    }
}
$requiredServerFeatures = @(
    'simulated recharge', 'single/ten card draws', 'normal adventure progression',
    'persistent card progression', 'collectible card identity', 'ambient world chat', 'contextual local world chat', 'bounded request persistence', 'equipment debug growth and challenge refill',
    'persistent skill upgrades', 'card enchant and evolution', 'four-star gacha pool', 'mixed gacha rewards',
    'native local recharge', 'monthly and short-term attendance', 'operation event switches', 'diamond gold exchange', 'vip privilege packages', 'full item shop', 'material and VIP gacha', 'gacha previews and tickets', 'persistent equipment and gems', 'versioned save profiles', 'fragment summons and chapter rewards', 'hidden adventure stages', 'equipment refinement awakening and gem crafting', 'box opening stage loot and sweeps', 'persistent user settings', 'separate native shops and bulk purchases', 'persistent helper gifts', 'persistent debug progression and original item sales', 'persistent original card training', 'persistent infinite challenge', 'persistent inn dice game', 'persistent profile frames rename and experience shop', 'persistent equipment extraction and engraving', 'recursive upgrade material composition', 'persistent original challenge tower', 'restored Pizidao collectible resources', 'persistent original transcendence', 'persistent native polish systems', 'persistent debug growth rules', 'atomic batch equipment extraction', 'persistent native raid battles', 'persistent original wander journey', 'persistent local guild management', 'persistent local friends', 'persistent local ranking boards', 'native mission title rewards', 'persistent faction bot battles', 'native friend bot duels', 'overflow-safe mission stamina rewards'
)
function Test-LocalServerReady {
    try {
        $health = Invoke-RestMethod -Uri 'http://127.0.0.1:58601/health' -TimeoutSec 2
    } catch { return $false }
    $ready = $health.status -eq 'ready' -and $health.directoryPort -eq 10101 -and $health.loginPort -eq 10102 -and $health.gamePort -eq 10103
    $missingFeatures = @($requiredServerFeatures | Where-Object { $health.data.localFeatures -notcontains $_ })
    if ($ready -and $missingFeatures.Count -gt 0) {
        $missingText = $missingFeatures -join ', '
        if ($ownedServer -and -not $ownedServer.HasExited) {
            throw "本次启动的服务端程序与启动器要求不匹配。程序：$serverExe；缺少功能：$missingText。请更新该服务端程序。"
        }
        throw "本地端口上已有不兼容的服务端；缺少功能：$missingText。当前配置程序：$serverExe。"
    }
    if ($ready) {
        $expectedRoot=(Get-NormalizedPath $SaveRoot)+'\'
        if (-not $health.saveProfile.directory -or -not (Get-NormalizedPath $health.saveProfile.directory).StartsWith($expectedRoot,[StringComparison]::OrdinalIgnoreCase)) {
            throw "本地服务端正在使用另一处或未确认的存档目录。请退出该游戏及服务端后重试。当前要求：$SaveRoot"
        }
        $script:launchContentSelection = if ($health.contentSelection) { [string]$health.contentSelection } else { $null }
        $selectionFile = Join-Path $SaveRoot 'mods.json'
        if (-not $script:launchContentSelection -and (Test-Path -LiteralPath $selectionFile)) {
            $installedMods = Get-Content -LiteralPath $selectionFile -Raw | ConvertFrom-Json
            if (@($installedMods.Mods | Where-Object { $_ -and -not $_.Disabled }).Count -gt 0) {
                throw '本地服务端缺少模组配置接口，请更新配套 Windows 版本。'
            }
        }
    }
    return $ready
}
$ownedServer = $null
$startupMutex = New-Object Threading.Mutex($false, 'Local\BnsmRecoveredGame.Startup')
$startupLocked = $false
$player = $null
$splash = $null
$dismissSplash = $null
$previousErrorMode=Set-BnsmChildErrorMode
$previousContentSelection=$env:BNSM_CONTENT_SELECTION
$previousModRoot=$env:BNSM_MOD_ROOT
$previousMode=$env:BNSM_CONNECTION_MODE
$previousHost=$env:BNSM_CONNECTION_HOST
$previousPort=$env:BNSM_CONNECTION_PORT
$previousIdentity=$env:BNSM_CONNECTION_IDENTITY
$previousCertificatePin=$env:BNSM_CONNECTION_CERTIFICATE_PIN
try {
    try { $startupLocked = $startupMutex.WaitOne(30000) }
    catch [Threading.AbandonedMutexException] { $startupLocked = $true }
    if (-not $startupLocked) { throw 'Another local game launcher is still starting. Try again shortly.' }
    $splashScript = Join-Path $PSScriptRoot 'StartupSplash.ps1'
    $splashImage = Join-Path $PSScriptRoot 'StartupSplash.png'
    if (-not $HeadlessTest -and (Test-Path -LiteralPath $splashScript) -and (Test-Path -LiteralPath $splashImage)) {
        try {
            $splashEvent = 'Local\BnsmStartupSplash.' + [Guid]::NewGuid().ToString('N')
            $dismissSplash = New-Object Threading.EventWaitHandle($false, 'ManualReset', $splashEvent)
            $splashArgs = @('-NoProfile','-STA','-ExecutionPolicy','Bypass','-File',('"' + $splashScript + '"'),'-LauncherPid',$PID,'-DismissEvent',$splashEvent)
            $splash = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -ArgumentList $splashArgs -WindowStyle Hidden -PassThru
        } catch { Write-Verbose ('启动徽标无法显示：' + $_.Exception.Message) }
    }
    Stop-RecoveredInstances
    if ($connection.useLocal) { Stop-RecoveredInstances -Server }
    if ($connection.useLocal -and -not (Test-LocalServerReady)) {
        $serverArgs=@('--save-root',('"'+$SaveRoot+'"'),'--legacy-save-directory',('"'+(Join-Path $PSScriptRoot 'LocalServer\saves')+'"'))
        $ownedServer = Start-Process -FilePath $serverExe -ArgumentList $serverArgs -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $logs 'local-game-server.stdout.log') -RedirectStandardError (Join-Path $logs 'local-game-server.stderr.log')
        $null=$ownedServer.Handle
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            if ($ownedServer.HasExited) {
                $ownedServer.WaitForExit()
                Write-Host ('Local server exited with code '+$ownedServer.ExitCode+'.')
                $errorFile=Join-Path $logs 'local-game-server.stderr.log'
                if(Test-Path -LiteralPath $errorFile) {Get-Content -LiteralPath $errorFile -Tail 20 | ForEach-Object {Write-Host $_}}
                throw ('Local server startup failed. See '+$errorFile+' and evidence/startup-diagnostic.json.')
            }
            if (Test-LocalServerReady) { break }
            Start-Sleep -Milliseconds 250
        }
        if (-not (Test-LocalServerReady)) { throw 'Local server did not become ready on ports 10101/10102/10103/58601.' }
    }
    $env:BNSM_MOD_ROOT=$SaveRoot
    if ($connection.useLocal) {
        $env:BNSM_CONTENT_SELECTION=$script:launchContentSelection
        $env:BNSM_CONNECTION_MODE='local'
        $env:BNSM_CONNECTION_HOST=$null
        $env:BNSM_CONNECTION_PORT=$null
        $env:BNSM_CONNECTION_IDENTITY=$null
        $env:BNSM_CONNECTION_CERTIFICATE_PIN=$null
        Write-Host ('存档目录：'+$SaveRoot+'；使用 Start-SaveManager.cmd 打开战灵助手管理存档和模组。')
    } else {
        $selectionFile=Join-Path $SaveRoot 'mods.json'
        $env:BNSM_CONTENT_SELECTION=$null
        if (Test-Path -LiteralPath $selectionFile -PathType Leaf) {
            if ((Get-Item -LiteralPath $selectionFile).Length -gt 65536) { throw '模组配置文件过大，请在战灵助手中检查。' }
            $env:BNSM_CONTENT_SELECTION=[IO.File]::ReadAllText($selectionFile)
        }
        $env:BNSM_CONNECTION_MODE='external'
        $env:BNSM_CONNECTION_HOST=$connection.host
        $env:BNSM_CONNECTION_PORT=[string]$connection.directoryPort
        $env:BNSM_CONNECTION_IDENTITY=$connection.identity
        $env:BNSM_CONNECTION_CERTIFICATE_PIN=$connection.certificatePin
        Write-Host ("外部服务器：{0}:{1}" -f $connection.host,$connection.directoryPort)
    }
    $playerLog = Join-Path $logs $(if ($HeadlessTest) { 'windows-client-headless.log' } else { 'windows-client.log' })
    $clientArgs = @('-logFile', ('"' + $playerLog + '"'))
    if ($Probe -or $HeadlessTest -or $GameplayTest) { $clientArgs += @('-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720') }
    else { $clientArgs += @(Get-BnsmDisplayArguments) }
    if ($Probe) { $clientArgs += '-bnsm-probe' }
    if ($GameplayTest) { $clientArgs += @('-bnsm-probe','-bnsm-autoconnect','-bnsm-gameplay-test') }
    if ($HeadlessTest) { $clientArgs += @('-batchmode','-nographics','-bnsm-headless-test','-bnsm-probe','-bnsm-autoconnect') }
    if ($HeadlessTest) {
        Write-Host 'Running background startup verification without a game window.'
        $player = Start-Process -FilePath $Client -WorkingDirectory (Split-Path -Parent $Client) -ArgumentList $clientArgs -WindowStyle Hidden -PassThru
    } else {
        Write-Host 'Starting Bnsm local client. Close the game to end this launcher.'
        $player = Start-Process -FilePath $Client -WorkingDirectory (Split-Path -Parent $Client) -ArgumentList $clientArgs -PassThru
    }
    # Keep the native handle so Windows PowerShell 5.1 can read ExitCode after exit.
    $null = $player.Handle
    $playerStartTicks = $player.StartTime.ToUniversalTime().Ticks.ToString()
    $replacementMarker = Join-Path $logs ('local-game-replaced-' + $player.Id + '.txt')
    $startupMutex.ReleaseMutex()
    $startupLocked = $false
    if ($splash) {
        $handoffDeadline = [DateTime]::UtcNow.AddSeconds(25)
        while (-not $player.HasExited -and -not $splash.HasExited -and [DateTime]::UtcNow -lt $handoffDeadline) {
            $player.Refresh()
            if ($player.MainWindowHandle -ne [IntPtr]::Zero) { break }
            Start-Sleep -Milliseconds 80
        }
        [void]$dismissSplash.Set()
    }
    $player.WaitForExit()
    $replaced = (Test-Path -LiteralPath $replacementMarker) -and ([IO.File]::ReadAllText($replacementMarker) -eq $playerStartTicks)
    if ($replaced) { Remove-Item -LiteralPath $replacementMarker -Force }
    if ($player.ExitCode -ne 0 -and -not $replaced) { throw "Client exited with code $($player.ExitCode). See $playerLog" }
} catch {
    $failure=$_
    try {$diagnostic=Write-BnsmStartupDiagnostic $serverExe $logs $failure.Exception.Message $ownedServer;Write-Host ('Startup diagnostic: '+$diagnostic)} catch {Write-Host 'Could not write startup diagnostic.'}
    throw $failure
} finally {
    if ($dismissSplash) {
        [void]$dismissSplash.Set()
        if ($splash) {
            [void]$splash.WaitForExit(1000)
            $splash.Dispose()
        }
        $dismissSplash.Dispose()
    }
    $env:BNSM_CONTENT_SELECTION=$previousContentSelection
    $env:BNSM_MOD_ROOT=$previousModRoot
    $env:BNSM_CONNECTION_MODE=$previousMode
    $env:BNSM_CONNECTION_HOST=$previousHost
    $env:BNSM_CONNECTION_PORT=$previousPort
    $env:BNSM_CONNECTION_IDENTITY=$previousIdentity
    $env:BNSM_CONNECTION_CERTIFICATE_PIN=$previousCertificatePin
    [BnsmLauncher.NativeErrorMode]::SetErrorMode($previousErrorMode) | Out-Null
    if ($startupLocked) { $startupMutex.ReleaseMutex() }
    $startupMutex.Dispose()
    if ($ownedServer -and -not $ownedServer.HasExited) {
        Stop-Process -Id $ownedServer.Id -Force -ErrorAction SilentlyContinue
        $ownedServer.WaitForExit(5000) | Out-Null
    }
}
