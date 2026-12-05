param([string]$SaveRoot,[string]$Server,[switch]$SmokeTest,[string]$SmokeOutput)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
try {
    if(-not $SaveRoot) {$SaveRoot=if($env:BNSM_SAVE_ROOT) {$env:BNSM_SAVE_ROOT} else {Join-Path $env:LOCALAPPDATA 'BnsmLocalGame'}}
    $SaveRoot=[IO.Path]::GetFullPath($SaveRoot)
    $testRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\Verification')) + [IO.Path]::DirectorySeparatorChar
    if($SmokeTest -and -not $SaveRoot.StartsWith($testRoot,[StringComparison]::OrdinalIgnoreCase)) {throw 'Smoke tests require a dedicated verification data root.'}
    if(-not $Server) {
        $Server=Join-Path $PSScriptRoot 'LocalServer\WindowsLatest\Bnsm.LocalServer.exe'
        $workspace=Join-Path $PSScriptRoot 'LocalWorkspace.json'
        if(Test-Path -LiteralPath $workspace) {$Server=(Get-Content -LiteralPath $workspace -Raw | ConvertFrom-Json).serverPath}
    }
    if($Server -and -not [IO.Path]::IsPathRooted($Server)) {$Server=Join-Path $PSScriptRoot $Server}
    if(-not (Test-Path -LiteralPath $Server)) {throw ('缺少本地服务端：'+$Server)}
    function Quote-NativeArgument([string]$Value) {
        $builder=New-Object Text.StringBuilder
        $null=$builder.Append([char]34);$slashes=0
        foreach($character in $Value.ToCharArray()) {
            if($character -eq [char]92) {$slashes++;continue}
            if($character -eq [char]34) {$null=$builder.Append([char]92,2*$slashes+1);$null=$builder.Append([char]34)}
            else {$null=$builder.Append([char]92,$slashes);$null=$builder.Append($character)}
            $slashes=0
        }
        $null=$builder.Append([char]92,2*$slashes);$null=$builder.Append([char]34)
        return $builder.ToString()
    }
    function Invoke-SaveCommand([string]$Operation,[string]$Id,[string]$Name,[string]$File,[switch]$Mod) {
        $values=@('--save-root',$SaveRoot)
        if($Mod) {
            if((Get-Item -LiteralPath $Server).VersionInfo.FileMinorPart -lt 1) {throw '请先更新配套 Windows 游戏和本地服务端，再管理模组。'}
            $values+=@('--mod-command',$Operation)
            if($Id) {$values+=@('--mod-id',$Id)}
            if($File) {$values+=@('--mod-file',$File)}
        } else {
            $values+=@('--save-command',$Operation,'--legacy-save-directory',(Join-Path $PSScriptRoot 'LocalServer\saves'))
            if($Id) {$values+=@('--profile-id',$Id)}
            if($Name) {$values+=@('--profile-name',$Name)}
            if($File) {$values+=@('--save-file',$File)}
        }
        $info=New-Object Diagnostics.ProcessStartInfo
        $info.FileName=$Server
        $info.Arguments=($values | ForEach-Object {Quote-NativeArgument $_}) -join ' '
        $info.UseShellExecute=$false;$info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
        $info.StandardOutputEncoding=New-Object Text.UTF8Encoding($false)
        $info.StandardErrorEncoding=New-Object Text.UTF8Encoding($false)
        $process=New-Object Diagnostics.Process
        $process.StartInfo=$info
        try {
            $null=$process.Start()
            $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
            if(-not $process.WaitForExit(30000)) {$process.Kill();throw '存档操作超时，请检查文件占用后重试。'}
            $text=$stdout.Result;$errorText=$stderr.Result
            if($process.ExitCode -ne 0) {throw $errorText.Trim()}
            return $text | ConvertFrom-Json
        } finally {$process.Dispose()}
    }
    function Prompt-Name([string]$Title,[string]$Default) {
        $dialog=New-Object Windows.Forms.Form
        $dialog.Text=$Title;$dialog.Size=New-Object Drawing.Size(430,170);$dialog.StartPosition='CenterParent';$dialog.FormBorderStyle='FixedDialog';$dialog.MaximizeBox=$false;$dialog.MinimizeBox=$false
        $inputBox=New-Object Windows.Forms.TextBox;$inputBox.SetBounds(20,20,370,28);$inputBox.MaxLength=40;$inputBox.Text=$Default
        $ok=New-Object Windows.Forms.Button;$ok.Text='确定';$ok.SetBounds(212,65,85,32);$ok.DialogResult='OK'
        $cancel=New-Object Windows.Forms.Button;$cancel.Text='取消';$cancel.SetBounds(305,65,85,32);$cancel.DialogResult='Cancel'
        $dialog.Controls.AddRange(@($inputBox,$ok,$cancel));$dialog.AcceptButton=$ok;$dialog.CancelButton=$cancel
        try {if($dialog.ShowDialog($form) -eq 'OK') {return $inputBox.Text}} finally {$dialog.Dispose()}
        return $null
    }
    $form=New-Object Windows.Forms.Form
    $form.Text='战灵助手';$form.ClientSize=New-Object Drawing.Size(880,538);$form.StartPosition='CenterScreen';$form.FormBorderStyle='FixedDialog';$form.MaximizeBox=$false
    $form.Font=New-Object Drawing.Font('Microsoft YaHei UI',10)
    $form.BackColor=[Drawing.Color]::FromArgb(244,246,249)
    $title=New-Object Windows.Forms.Label;$title.Text='选择一段冒险，继续或重新开始';$title.SetBounds(22,18,820,36);$title.Font=New-Object Drawing.Font('Microsoft YaHei UI',18,[Drawing.FontStyle]::Bold)
    $description=New-Object Windows.Forms.Label;$description.Text=('存档独立于游戏版本保存，更新后自动继承。'+[Environment]::NewLine+$SaveRoot);$description.SetBounds(24,62,826,45)
    $list=New-Object Windows.Forms.ListView;$list.SetBounds(24,118,830,218);$list.View='Details';$list.FullRowSelect=$true;$list.MultiSelect=$false;$list.HideSelection=$false
    $null=$list.Columns.Add('存档名称',370);$null=$list.Columns.Add('状态',130);$null=$list.Columns.Add('备份数',90);$null=$list.Columns.Add('创建时间',210)
    $status=New-Object Windows.Forms.Label;$status.SetBounds(24,492,830,28);$status.ForeColor=[Drawing.Color]::FromArgb(67,77,92)
    $form.Controls.AddRange(@($title,$description,$list,$status))
    $mutations=New-Object 'Collections.Generic.List[Windows.Forms.Button]'
    $script:managerBusy=$false
    function Selected-Profile {
        if($list.SelectedItems.Count -eq 0) {throw '请先选择一个存档。'}
        return $list.SelectedItems[0].Tag
    }
    function Refresh-Profiles([string]$Selected) {
        $state=Invoke-SaveCommand 'list'
        if(-not $Selected -and $list.SelectedItems.Count -gt 0) {$Selected=$list.SelectedItems[0].Tag.Id}
        if(-not $Selected) {$Selected=$state.activeProfileId}
        $list.BeginUpdate()
        try {
            $list.Items.Clear();$script:managerBusy=$false
            foreach($profile in @($state.profiles)) {
                if($profile.busy) {$script:managerBusy=$true}
                $row=New-Object Windows.Forms.ListViewItem($profile.Name)
                $row.Tag=$profile
                $label=if($profile.busy) {'游戏运行中'} elseif($profile.active) {'当前存档'} else {'可切换'}
                $null=$row.SubItems.Add($label);$null=$row.SubItems.Add([string]$profile.backups);$null=$row.SubItems.Add(([datetime]$profile.CreatedUtc).ToLocalTime().ToString('yyyy-MM-dd HH:mm'))
                $null=$list.Items.Add($row)
                if($profile.Id -eq $Selected) {$row.Selected=$true}
            }
        } finally {$list.EndUpdate()}
        foreach($button in $mutations) {$button.Enabled=-not $script:managerBusy}
        $status.Text=if($script:managerBusy) {'游戏正在运行。请先正常退出游戏，再新建、切换或恢复存档。'} else {'每次启动自动备份；恢复前也会保存当前进度。导入会新增存档，不覆盖旧档。'}
    }
    function Run-Action([scriptblock]$Action) {
        try {& $Action} catch {[Windows.Forms.MessageBox]::Show($form,$_.Exception.Message,'存档操作未完成','OK','Warning') | Out-Null}
    }
    function Add-Button([string]$Text,[int]$X,[int]$Y,[scriptblock]$Action,[bool]$Mutating=$true) {
        $button=New-Object Windows.Forms.Button;$button.Text=$Text;$button.SetBounds($X,$Y,192,36)
        $button.Add_Click($Action);$form.Controls.Add($button)
        if($Mutating) {$mutations.Add($button)}
        return $button
    }
    $null=Add-Button '新建存档' 24 350 {Run-Action {$name=Prompt-Name '新建存档：旧进度会保留' ('新冒险 '+(Get-Date -Format 'MM-dd HH:mm'));if($name) {$r=Invoke-SaveCommand 'new' -Name $name;Refresh-Profiles $r.profile.Id}}}
    $null=Add-Button '切换为当前存档' 236 350 {Run-Action {$p=Selected-Profile;$null=Invoke-SaveCommand 'switch' -Id $p.Id;Refresh-Profiles $p.Id}}
    $null=Add-Button '重命名' 448 350 {Run-Action {$p=Selected-Profile;$name=Prompt-Name '重命名存档' $p.Name;if($name) {$null=Invoke-SaveCommand 'rename' -Id $p.Id -Name $name;Refresh-Profiles $p.Id}}}
    $null=Add-Button '立即备份' 660 350 {Run-Action {$p=Selected-Profile;$r=Invoke-SaveCommand 'backup' -Id $p.Id;Refresh-Profiles $p.Id;[Windows.Forms.MessageBox]::Show($form,('备份已保存：'+[Environment]::NewLine+$r.path),'备份完成') | Out-Null}}
    $null=Add-Button '导出备份到文件' 24 398 {Run-Action {
        $p=Selected-Profile;$picker=New-Object Windows.Forms.SaveFileDialog;$picker.Filter='剑灵存档备份|*.bnsm-save.zip';$picker.FileName='BnsmSave-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.bnsm-save.zip'
        try {if($picker.ShowDialog($form) -eq 'OK') {$null=Invoke-SaveCommand 'export' -Id $p.Id -File $picker.FileName;$status.Text='存档已导出，可用于另一台电脑或手动备份。'}} finally {$picker.Dispose()}
    }}
    $null=Add-Button '导入旧档 / 备份' 236 398 {Run-Action {
        $picker=New-Object Windows.Forms.OpenFileDialog;$picker.Filter='本地存档|*.bnsm-save.zip;players.json|存档备份|*.bnsm-save.zip|旧版玩家存档|players.json'
        try {if($picker.ShowDialog($form) -eq 'OK') {$name=Prompt-Name '为导入的进度命名' '导入的冒险';if($name) {$r=Invoke-SaveCommand 'import' -Name $name -File $picker.FileName;Refresh-Profiles $r.profile.Id}}} finally {$picker.Dispose()}
    }}
    $null=Add-Button '从备份恢复所选档' 448 398 {Run-Action {
        $p=Selected-Profile;$picker=New-Object Windows.Forms.OpenFileDialog;$picker.Filter='剑灵存档备份|*.bnsm-save.zip';$folder=Join-Path $SaveRoot ('backups\'+$p.Id);if(Test-Path -LiteralPath $folder) {$picker.InitialDirectory=$folder}
        try {if($picker.ShowDialog($form) -eq 'OK' -and [Windows.Forms.MessageBox]::Show($form,('恢复“'+$p.Name+'”到所选备份？当前进度会先自动备份。'),'恢复存档','OKCancel','Question') -eq 'OK') {$null=Invoke-SaveCommand 'restore' -Id $p.Id -File $picker.FileName;Refresh-Profiles $p.Id}} finally {$picker.Dispose()}
    }}
    $null=Add-Button '打开存档目录' 660 398 {Run-Action {Start-Process explorer.exe -ArgumentList ('"'+$SaveRoot+'"')}} $false
    $null=Add-Button '刷新列表' 24 446 {Run-Action {Refresh-Profiles}} $false
    $null=Add-Button '归档所选存档' 236 446 {Run-Action {
        $p=Selected-Profile
        if([Windows.Forms.MessageBox]::Show($form,('归档“'+$p.Name+'”？完整进度与备份会保留，可通过导入备份恢复。当前存档需先切换后才能归档。'),'归档存档','OKCancel','Question') -eq 'OK') {$null=Invoke-SaveCommand 'archive' -Id $p.Id;Refresh-Profiles}
    }}
    function Show-Mods {
        $modForm=New-Object Windows.Forms.Form
        $modForm.Text='战灵助手 · 模组'
        $modForm.ClientSize=New-Object Drawing.Size(628,344)
        $modForm.StartPosition='CenterParent'
        $modForm.Font=$form.Font
        $modForm.FormBorderStyle='FixedDialog'
        $modForm.MaximizeBox=$false
        $note=New-Object Windows.Forms.Label
        $note.Text='模组对本机所有存档生效。下次启动游戏时应用。'
        $note.SetBounds(18,14,596,30)
        $modList=New-Object Windows.Forms.ListView
        $modList.SetBounds(18,46,592,229)
        $modList.View='Details'
        $modList.FullRowSelect=$true
        $modList.MultiSelect=$false
        $modList.HideSelection=$false
        $null=$modList.Columns.Add('模组',365)
        $null=$modList.Columns.Add('版本',90)
        $null=$modList.Columns.Add('状态',110)
        $modForm.Controls.AddRange(@($note,$modList))
        function Update-ModList {
            $result=Invoke-SaveCommand 'list' -Mod
            $modList.Items.Clear()
            foreach($mod in $result.mods) {
                $name=if($mod.name){$mod.name}else{$mod.id}
                $row=New-Object Windows.Forms.ListViewItem($name)
                $row.Tag=$mod
                $null=$row.SubItems.Add([string]$mod.version)
                $null=$row.SubItems.Add($(if($mod.enabled){'已启用'}else{'已停用'}))
                $null=$modList.Items.Add($row)
            }
        }
        function Selected-Mod {
            if($modList.SelectedItems.Count -ne 1){throw '请先选择一个模组。'}
            return $modList.SelectedItems[0].Tag
        }
        $handlers=@(
            { $picker=New-Object Windows.Forms.OpenFileDialog
              try {
                $picker.Filter='模组 ZIP (*.zip)|*.zip'
                if($picker.ShowDialog($modForm) -eq 'OK'){
                    $null=Invoke-SaveCommand 'import' -File $picker.FileName -Mod
                    Update-ModList
                }
              } finally {$picker.Dispose()} },
            { $mod=Selected-Mod;$null=Invoke-SaveCommand 'enable' -Id $mod.id -Mod;Update-ModList },
            { $mod=Selected-Mod;$null=Invoke-SaveCommand 'disable' -Id $mod.id -Mod;Update-ModList },
            { $mod=Selected-Mod
              if([Windows.Forms.MessageBox]::Show($modForm,('移除“'+$mod.id+'”？可以重新导入原 ZIP。'),'移除模组','OKCancel','Question') -eq 'OK'){
                $null=Invoke-SaveCommand 'remove' -Id $mod.id -Mod;Update-ModList
              } }
        )
        $labels=@('导入 ZIP','启用','停用','移除')
        for($index=0;$index -lt $labels.Count;$index++){
            $control=New-Object Windows.Forms.Button
            $control.Text=$labels[$index]
            $control.SetBounds((18+$index*150),291,142,34)
            $control.Enabled=-not $script:managerBusy
            $control.Tag=$handlers[$index]
            $control.Add_Click({
                param($sender,$eventArgs)
                try { & $sender.Tag }
                catch { [Windows.Forms.MessageBox]::Show($modForm,$_.Exception.Message,'模组操作失败') | Out-Null }
            })
            $modForm.Controls.Add($control)
        }
        try {Update-ModList;$null=$modForm.ShowDialog($form)} finally {$modForm.Dispose()}
    }

    $null=Add-Button '模组管理' 448 446 {Run-Action {Show-Mods}} $false
    $null=Add-Button '启动所选存档' 660 446 {Run-Action {
        $p=Selected-Profile;$null=Invoke-SaveCommand 'switch' -Id $p.Id
        $shell=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        Start-Process $shell -WindowStyle Hidden -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+(Join-Path $PSScriptRoot 'Start-LocalGame.ps1')+'"'),'-SaveRoot',('"'+$SaveRoot+'"'))
        $form.Close()
    }}
    Refresh-Profiles
    if($SmokeTest) {
        $r=Invoke-SaveCommand 'new' -Name '中文 空格 "引号"';$testId=$r.profile.Id
        if($r.profile.Name -ne '中文 空格 "引号"') {throw 'Native argument quoting changed the profile name.'}
        $null=Invoke-SaveCommand 'rename' -Id $testId -Name '窗口测试存档'
        $null=Invoke-SaveCommand 'backup' -Id $testId
        $export=Join-Path $SaveRoot '导出 空格.bnsm-save.zip';$null=Invoke-SaveCommand 'export' -Id $testId -File $export
        $null=Invoke-SaveCommand 'import' -Name '导入测试' -File $export
        $null=Invoke-SaveCommand 'restore' -Id $testId -File $export
        Refresh-Profiles $testId
        $form.Show();[Windows.Forms.Application]::DoEvents()
        if(-not $SmokeOutput) {$SmokeOutput=Join-Path $SaveRoot 'ui-test'}
        $null=New-Item -ItemType Directory -Path $SmokeOutput -Force
        $bitmap=New-Object Drawing.Bitmap($form.Width,$form.Height);$form.DrawToBitmap($bitmap,(New-Object Drawing.Rectangle(0,0,$form.Width,$form.Height)));$bitmap.Save((Join-Path $SmokeOutput 'save-manager.png'));$bitmap.Dispose()
        @{passed=($list.Items.Count -ge 3 -and $mutations.Count -eq 9 -and -not $script:managerBusy);profiles=$list.Items.Count;buttons=$mutations.Count;nativeQuotedArguments=$true;encoding='Windows PowerShell 5.1 + UTF-8';productionSaveUsed=$false} | ConvertTo-Json | Set-Content (Join-Path $SmokeOutput 'save-manager-ui-test.json') -Encoding UTF8
        $form.Close();$form.Dispose();exit 0
    }
    $timer=New-Object Windows.Forms.Timer;$timer.Interval=3000
    $timer.Add_Tick({try {Refresh-Profiles} catch {$status.Text=$_.Exception.Message}});$timer.Start()
    try {$null=$form.ShowDialog()} finally {$timer.Stop();$timer.Dispose();$form.Dispose()}
} catch {
    if($SmokeTest) {throw}
    [Windows.Forms.MessageBox]::Show($_.Exception.Message,'无法打开存档管理','OK','Error') | Out-Null
    exit 1
}
