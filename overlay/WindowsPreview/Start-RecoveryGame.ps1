param([string]$Client,[switch]$Probe,[switch]$HeadlessTest,[string]$SaveRoot,[switch]$GameplayTest,[switch]$ServerSettings,[string]$ConnectionFile)
$ErrorActionPreference='Stop'
# The user's established PC entry retains the original production save workspace.
# Start-Unity6-Preview.cmd continues to use its separate preview workspace.
if(-not $SaveRoot -and -not $HeadlessTest -and -not $GameplayTest) {
    $SaveRoot=if($env:BNSM_SAVE_ROOT){$env:BNSM_SAVE_ROOT}else{Join-Path $env:LOCALAPPDATA 'BnsmLocalGame'}
}
$launchOptions=@{}+ $PSBoundParameters
if($SaveRoot){$launchOptions.SaveRoot=$SaveRoot}
& (Join-Path $PSScriptRoot 'Start-LocalGame.ps1') @launchOptions
