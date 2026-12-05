function Get-BnsmRuntimeInfo([string]$Executable) {
    $configPath=[IO.Path]::ChangeExtension($Executable,'.runtimeconfig.json')
    $framework='unknown'
    if(Test-Path -LiteralPath $configPath) {
        $config=Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
        $framework=$config.runtimeOptions.tfm
    }
    $os=Get-CimInstance Win32_OperatingSystem
    return [pscustomobject]@{windowsVersion=$os.Version;windowsCaption=$os.Caption;is64BitOS=[Environment]::Is64BitOperatingSystem;framework=$framework;server=$Executable}
}
function Test-BnsmRuntime([string]$Executable) {
    $info=Get-BnsmRuntimeInfo $Executable
    if(-not $info.is64BitOS) {throw 'The local server requires 64-bit Windows. A 32-bit Windows system cannot run this package.'}
    if(([version]$info.windowsVersion) -lt [version]'10.0.14393') {
        throw ('This package requires Windows 10 x64 (1607 or later) or Windows 11. Current Windows: '+$info.windowsVersion+'. Windows 7/8.1 cannot run the bundled server runtime.')
    }
    $folder=Split-Path -Parent $Executable
    foreach($file in @('Bnsm.LocalServer.exe','Bnsm.LocalServer.dll','Bnsm.LocalServer.runtimeconfig.json','Bnsm.ServerCore.dll','hostfxr.dll','hostpolicy.dll','coreclr.dll')) {
        if(-not (Test-Path -LiteralPath (Join-Path $folder $file))) {throw ('Incomplete game package; extract the entire ZIP into a new folder. Missing server file: '+$file)}
    }
    return $info
}
function Set-BnsmChildErrorMode {
    if(-not ('BnsmLauncher.NativeErrorMode' -as [type])) {
        Add-Type -TypeDefinition 'namespace BnsmLauncher { public static class NativeErrorMode { [System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode); } }'
    }
    # Child processes inherit the launcher mode: report native startup failures through exit codes/logs.
    return [BnsmLauncher.NativeErrorMode]::SetErrorMode(0x8003)
}
function Write-BnsmStartupDiagnostic([string]$Executable,[string]$LogDirectory,[string]$Reason,$ServerProcess,[string]$ErrorLog) {
    $exitCode=$null;$nativeCode=$null
    if($ServerProcess -and $ServerProcess.HasExited) {
        $exitCode=$ServerProcess.ExitCode
        if($null -ne $exitCode) {$nativeCode='0x'+[BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$exitCode),0).ToString('X8')}
    }
    $stderr=if($ErrorLog) {$ErrorLog} else {Join-Path $LogDirectory 'local-game-server.stderr.log'}
    $info=Get-BnsmRuntimeInfo $Executable
    $report=[ordered]@{timeUtc=[DateTime]::UtcNow.ToString('o');reason=$Reason;runtime=$info;exitCode=$exitCode;nativeExitCode=$nativeCode;stderrTail=@()}
    if(Test-Path -LiteralPath $stderr) {$report.stderrTail=@(Get-Content -LiteralPath $stderr -Tail 35)}
    $destination=Join-Path $LogDirectory 'startup-diagnostic.json'
    $report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $destination -Encoding UTF8
    return $destination
}
function ConvertTo-BnsmDisplayChoice([string]$Value, [int]$DesktopWidth, [int]$DesktopHeight) {
    $width=1280; $height=720; $full=0
    $parts=$Value.Split('|')
    $valid=$parts.Count -eq 3 -and [int]::TryParse($parts[0],[ref]$width) -and [int]::TryParse($parts[1],[ref]$height) -and [int]::TryParse($parts[2],[ref]$full)
    if(-not $valid -or $width -lt 640 -or $height -lt 360 -or $width -gt 16384 -or $height -gt 8640 -or $width -le $height -or $full -notin @(0,1)) {
        $width=1280; $height=720; $full=0
    }
    $DesktopWidth=[Math]::Max(800,$DesktopWidth); $DesktopHeight=[Math]::Max(600,$DesktopHeight)
    if($full) {
        if($width -gt $DesktopWidth -or $height -gt $DesktopHeight) {$width=$DesktopWidth; $height=$DesktopHeight}
    } else {
        # Match LocalDisplaySettings.FitWindow before Unity creates any window.
        $scale=[Math]::Min(1.0,[Math]::Min(($DesktopWidth-24.0)/$width,($DesktopHeight-72.0)/$height))
        $width=[Math]::Max(640,[int][Math]::Round($width*$scale)); $height=[Math]::Max(360,[int][Math]::Round($height*$scale))
    }
    return [pscustomobject]@{width=$width;height=$height;fullscreen=$full}
}
function Get-BnsmDisplayArguments([string]$PreferenceKey='Bnsm.Display.v1') {
    # Read only this game's display preference; no registry or player-save writes.
    $value=''; $key=$null
    try {
        $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\NCSOFT\战斗吧剑灵')
        if($key) {
            foreach($name in $key.GetValueNames()) {
                if($name -ne $PreferenceKey -and -not $name.StartsWith($PreferenceKey+'_h',[StringComparison]::Ordinal)) {continue}
                $stored=$key.GetValue($name)
                $value=if($stored -is [byte[]]) {[Text.Encoding]::UTF8.GetString($stored).TrimEnd([char]0)} else {[string]$stored}
                break
            }
        }
    } catch { $value='' } finally { if($key) {$key.Dispose()} }
    Add-Type -AssemblyName System.Windows.Forms
    $bounds=[Windows.Forms.Screen]::PrimaryScreen.Bounds
    $choice=ConvertTo-BnsmDisplayChoice $value $bounds.Width $bounds.Height
    return @('-screen-fullscreen',[string]$choice.fullscreen,'-screen-width',[string]$choice.width,'-screen-height',[string]$choice.height)
}
