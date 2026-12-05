param([string]$Output = '', [string]$WindowsCore = '', [string]$EmbeddedCore = '', [string]$HandshakeProof = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$builds = Join-Path $root 'Builds'
if (-not $Output) { $Output = Join-Path $builds '.staging/BnsmDedicatedServer-Windows-x64' }
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw '请为这次验证选择一个空的打包目录。' }
$release = Get-Content (Join-Path $builds 'latest-artifacts.json') -Raw | ConvertFrom-Json
$pc = if ($WindowsCore) { [IO.Path]::GetFullPath($WindowsCore) } else { Join-Path (Split-Path $release.windows.server -Parent) 'Bnsm.ServerCore.dll' }
$android = if ($EmbeddedCore) { [IO.Path]::GetFullPath($EmbeddedCore) } else { Join-Path $root 'Project/Assets/Plugins/EmbeddedServer/Bnsm.EmbeddedServer.dll' }
$windowsHash = $release.windows.serverCoreSha256
$androidHash = $release.integratedTrial.embeddedCoreSha256
if ($HandshakeProof) {
    $proof = Get-Content -LiteralPath $HandshakeProof -Raw | ConvertFrom-Json
    if (-not $proof.passed -or $proof.windows.checks -lt 25 -or $proof.android.checks -ne $proof.windows.checks) {
        throw '需要配套的 Windows 和 Android 握手校验结果。'
    }
    $windowsHash = $proof.windows.coreSha256
    $androidHash = $proof.android.coreSha256
}
if ((Get-FileHash $pc -Algorithm SHA256).Hash -ne $windowsHash -or
    (Get-FileHash $android -Algorithm SHA256).Hash -ne $androidHash) {
    throw '正式版服务端文件和发布校验记录不一致。'
}

$work = Join-Path (Split-Path $Output -Parent) ('dedicated-build-' + [guid]::NewGuid().ToString('N'))
$manifests = Join-Path $work 'content'
New-Item -ItemType Directory -Path (Join-Path $manifests 'LocalContent'), $Output -Force | Out-Null
$windowsAssembly = [Reflection.Assembly]::LoadFile($pc)
$androidAssembly = [Reflection.Assembly]::LoadFile($android)
$targetRevision = $windowsAssembly.GetType('LocalContentHandshake').GetField('RulesRevision',[Reflection.BindingFlags]'Static,NonPublic').GetRawConstantValue()
$androidRevision = $androidAssembly.GetType('LocalContentHandshake').GetField('RulesRevision',[Reflection.BindingFlags]'Static,NonPublic').GetRawConstantValue()
if ($targetRevision -ne $androidRevision) { throw 'Windows 和 Android 的握手版本不一致。' }
if ($targetRevision -ne [int](Select-String -LiteralPath (Join-Path $root 'Project/Assets/Scripts/Assembly-CSharp/LocalContentHandshake.cs') -Pattern 'RulesRevision\s*=\s*(\d+)').Matches[0].Groups[1].Value) {
    throw '正式版服务端内容与当前源代码的握手版本不一致。'
}
foreach ($name in @('LocalContent/Hong.json', 'LocalContent/Profile.json', 'LocalStoryCatalog.json')) {
    $source = $windowsAssembly.GetManifestResourceStream($name)
    $mobile = $androidAssembly.GetManifestResourceStream($name)
    try {
        if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($source)) -ne
            [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($mobile))) {
            throw "Windows 和 Android 正式版内容不同 $name"
        }
        $source.Position = 0
        $target = [IO.File]::Create((Join-Path $manifests $name))
        try { $source.CopyTo($target) } finally { $target.Dispose() }
    } finally { $source.Dispose(); $mobile.Dispose() }
}

$server = Join-Path $Output 'Server'
$project = Join-Path $root 'ServerBuildSource/WindowsHost/Bnsm.WindowsHost.csproj'
dotnet publish $project -c Release -r win-x64 --self-contained true --artifacts-path (Join-Path $work 'dotnet') -p:DebugType=None "-p:BnsmReleaseContentDirectory=$manifests" -o $server
if ($LASTEXITCODE -ne 0) { throw "构建失败，退出代码 $LASTEXITCODE" }

$sourceDirectory = Join-Path $root 'ServerBuildSource/WindowsHost/Dedicated'
$dataParent = Join-Path $Output 'LocalServer'
New-Item -ItemType Directory -Path $dataParent | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'WindowsPreview/LocalServer/data') -Destination $dataParent -Recurse
foreach ($script in @('Start-Server', 'Manage-AI', 'Server-Console')) {
    Get-Content -LiteralPath (Join-Path $sourceDirectory "$script.ps1") -Raw |
        Set-Content -LiteralPath (Join-Path $Output "$script.ps1") -Encoding utf8BOM
    $pause = switch ($script) {
        'Start-Server' { 'if errorlevel 1 pause' }
        'Manage-AI' { 'if "%~1"=="" pause' }
        default { 'rem The command window stays open in interactive mode.' }
    }
    @('@echo off', ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0' + $script + '.ps1" %*'),
        $pause) | Set-Content -LiteralPath (Join-Path $Output "$script.cmd") -Encoding ascii
}
Copy-Item -LiteralPath (Join-Path $sourceDirectory 'README.md'), (Join-Path $sourceDirectory 'server.json') -Destination $Output
Write-Output $Output
