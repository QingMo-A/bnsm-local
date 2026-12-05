function Read-BnsmConnection([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        return [pscustomobject]@{ useLocal=$true; host=''; directoryPort=10101 }
    }
    $settings=Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($settings.useLocal -isnot [bool]) { throw '服务器设置无效。请打开“服务器设置”重新保存。' }
    $identity = ''
    if ($settings.identityProtected) {
        Add-Type -AssemblyName System.Security
        $bytes = [Convert]::FromBase64String($settings.identityProtected)
        $identity = [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect(
            $bytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser))
    }
    $settings | Add-Member -NotePropertyName identity -NotePropertyValue $identity -Force
    if (-not $settings.useLocal) {
        Confirm-BnsmExternalEndpoint ([string]$settings.host) ([string]$settings.directoryPort)
        Confirm-BnsmSecureIdentity $identity ([string]$settings.certificatePin)
    }
    return $settings
}

function Confirm-BnsmSecureIdentity([string]$Identity,[string]$Pin) {
    if (-not $Identity -and -not $Pin) { return }
    if ($Identity -cnotmatch '^[A-Za-z0-9_.@-]{1,128}:[A-Fa-f0-9]{64}$' -or $Pin -cnotmatch '^[A-Fa-f0-9]{64}$') {
        throw '请填写完整的连接凭据和 64 位证书指纹。'
    }
}

function Confirm-BnsmExternalEndpoint([string]$Address,[string]$PortText) {
    $kind=[Uri]::CheckHostName($Address)
    if ($kind -ne [UriHostNameType]::IPv4 -and $kind -ne [UriHostNameType]::Dns) {
        throw '请输入服务器 IPv4 地址或域名，端口填写在下一栏。'
    }
    $port=0
    if (-not [int]::TryParse($PortText,[ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        throw '目录服端口必须在 1–65535 之间。'
    }
}

function Write-BnsmConnection([string]$Path,$Settings) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    $temporary=$Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    try {
        [IO.File]::WriteAllText($temporary,($Settings | ConvertTo-Json -Compress),(New-Object Text.UTF8Encoding($false)))
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temporary,$Path,[NullString]::Value) }
        else { [IO.File]::Move($temporary,$Path) }
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

function Show-BnsmConnectionSettings([string]$Path,[switch]$SaveOnly) {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    [Windows.Forms.Application]::EnableVisualStyles()
    $loadFailure=''
    try { $current=Read-BnsmConnection $Path }
    catch {
        $loadFailure=$_.Exception.Message
        $current=[pscustomobject]@{ useLocal=$true; host=''; directoryPort=10101 }
    }

    $dialog=New-Object Windows.Forms.Form
    $dialog.Text='战斗吧剑灵 · 服务器设置'
    $dialog.StartPosition='CenterScreen'
    $dialog.FormBorderStyle='FixedDialog'
    $dialog.AutoScaleMode='Font'
    $dialog.Font=New-Object Drawing.Font('Microsoft YaHei UI',10)
    $dialog.ClientSize=New-Object Drawing.Size(460,371)
    $dialog.MinimizeBox=$false
    $dialog.MaximizeBox=$false
    $local=New-Object Windows.Forms.CheckBox
    $local.Text='使用本地服务端'
    $local.Checked=$current.useLocal
    $local.SetBounds(22,18,416,30)
    $dialog.Controls.Add($local)
    $hostLabel=New-Object Windows.Forms.Label
    $hostLabel.Text='服务器 IPv4 地址或域名'
    $hostLabel.SetBounds(22,62,208,22)
    $dialog.Controls.Add($hostLabel)
    $address=New-Object Windows.Forms.TextBox
    $address.Text=[string]$current.host
    $address.SetBounds(22,87,279,27)
    $dialog.Controls.Add($address)
    $portLabel=New-Object Windows.Forms.Label
    $portLabel.Text='目录服端口'
    $portLabel.SetBounds(319,62,116,22)
    $dialog.Controls.Add($portLabel)
    $port=New-Object Windows.Forms.TextBox
    $port.Text=[string]$current.directoryPort
    $port.MaxLength=5
    $port.SetBounds(319,87,118,27)
    $dialog.Controls.Add($port)
    $identityLabel=New-Object Windows.Forms.Label
    $identityLabel.Text='安全外服连接凭据'
    $identityLabel.SetBounds(22,124,416,22)
    $dialog.Controls.Add($identityLabel)
    $identity=New-Object Windows.Forms.TextBox
    $identity.UseSystemPasswordChar=$true
    $identity.MaxLength=193
    $identity.Text=[string]$current.identity
    $identity.SetBounds(22,149,415,27)
    $dialog.Controls.Add($identity)
    $pinLabel=New-Object Windows.Forms.Label
    $pinLabel.Text='证书 SHA-256 指纹'
    $pinLabel.SetBounds(22,184,416,22)
    $dialog.Controls.Add($pinLabel)
    $pin=New-Object Windows.Forms.TextBox
    $pin.MaxLength=64
    $pin.Text=[string]$current.certificatePin
    $pin.SetBounds(22,209,415,27)
    $dialog.Controls.Add($pin)
    $info=New-Object Windows.Forms.Label
    $info.Text=if($loadFailure){$loadFailure}else{'勾选后将自动启动本机服务端并连接。'}
    $info.SetBounds(22,251,416,56)
    $dialog.Controls.Add($info)
    $apply=New-Object Windows.Forms.Button
    $apply.Text=if($SaveOnly){'保存'}else{'保存并启动'}
    $apply.SetBounds(318,319,119,34)
    $dialog.Controls.Add($apply)
    $cancel=New-Object Windows.Forms.Button
    $cancel.Text='取消'
    $cancel.DialogResult='Cancel'
    $cancel.SetBounds(211,319,95,34)
    $dialog.Controls.Add($cancel)
    $dialog.AcceptButton=$apply
    $dialog.CancelButton=$cancel
    $address.Enabled=-not $local.Checked
    $port.Enabled=-not $local.Checked
    $identity.Enabled=-not $local.Checked
    $pin.Enabled=-not $local.Checked
    $local.Add_CheckedChanged({
        $address.Enabled=-not $local.Checked
        $port.Enabled=-not $local.Checked
        $identity.Enabled=-not $local.Checked
        $pin.Enabled=-not $local.Checked
        $info.Text=if($local.Checked){'将自动启动本机服务端并连接。'}else{'安全外服需填写服主发放的凭据及证书指纹。两栏留空使用旧版局域网连接。'}
    })
    $apply.Add_Click({
        try {
            $value=[pscustomobject]@{ useLocal=$local.Checked; host=$address.Text.Trim(); directoryPort=[int]$current.directoryPort
                identityProtected=[string]$current.identityProtected; certificatePin=[string]$current.certificatePin }
            if (-not $local.Checked) {
                Confirm-BnsmExternalEndpoint $value.host $port.Text
                $secret=$identity.Text.Trim()
                $value.certificatePin=$pin.Text.Trim()
                Confirm-BnsmSecureIdentity $secret $value.certificatePin
                $value.identityProtected=''
                if ($secret) {
                    Add-Type -AssemblyName System.Security
                    $value.identityProtected=[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect(
                        [Text.Encoding]::UTF8.GetBytes($secret), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser))
                }
                $value.directoryPort=[int]$port.Text
            }
            Write-BnsmConnection $Path $value
            $dialog.DialogResult='OK'
        } catch { $info.Text=$_.Exception.Message }
    })
    try { return $dialog.ShowDialog() -eq 'OK' }
    finally { $dialog.Dispose() }
}
