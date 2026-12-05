param([Parameter(Mandatory=$true)][int]$LauncherPid,
      [Parameter(Mandatory=$true)][string]$DismissEvent)
$ErrorActionPreference='Stop'

$event=[Threading.EventWaitHandle]::OpenExisting($DismissEvent)
try {
    try { $owner=[Diagnostics.Process]::GetProcessById($LauncherPid) } catch { return }
    try {
        Add-Type -AssemblyName PresentationFramework
        $bitmap=New-Object Windows.Media.Imaging.BitmapImage
        $bitmap.BeginInit()
        $bitmap.CacheOption=[Windows.Media.Imaging.BitmapCacheOption]::OnLoad
        $bitmap.UriSource=[uri](Join-Path $PSScriptRoot 'StartupSplash.png')
        $bitmap.EndInit()
        $bitmap.Freeze()

        $work=[Windows.SystemParameters]::WorkArea
        $noticeScale=$bitmap.PixelWidth / 1536.0
        $noticeHeight=142*$noticeScale
        $ratio=($bitmap.PixelHeight+$noticeHeight) / $bitmap.PixelWidth
        $width=[Math]::Min(930,[Math]::Min($work.Width*.78,$work.Height*.78/$ratio))
        $window=New-Object Windows.Window
        $window.Title='战斗吧剑灵 · 正在启动'
        $window.Width=$width
        $window.Height=$width*$ratio
        $window.WindowStyle='None'
        $window.ResizeMode='NoResize'
        $window.AllowsTransparency=$true
        $window.Background=[Windows.Media.Brushes]::Transparent
        $window.WindowStartupLocation='CenterScreen'
        $window.ShowInTaskbar=$false
        $window.ShowActivated=$false
        $window.Topmost=$true
        $canvas=New-Object Windows.Controls.Canvas
        $canvas.Width=$bitmap.PixelWidth
        $canvas.Height=$bitmap.PixelHeight+$noticeHeight
        $canvas.IsHitTestVisible=$false
        $art=New-Object Windows.Controls.Image
        $art.Source=$bitmap
        $art.Width=$canvas.Width
        $art.Height=$bitmap.PixelHeight
        [void]$canvas.Children.Add($art)

        $notice=New-Object Windows.Controls.Border
        $notice.Width=$canvas.Width*.82
        $notice.Height=118*$noticeScale
        $notice.CornerRadius=[Windows.CornerRadius]::new(12*$noticeScale)
        $notice.Background=[Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromArgb(247,14,20,29))
        $notice.BorderBrush=[Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(65,80,92))
        $notice.BorderThickness=[Windows.Thickness]::new(1)
        $copy=New-Object Windows.Controls.StackPanel
        $copy.VerticalAlignment='Center'
        $copy.Margin=[Windows.Thickness]::new(22*$noticeScale,0,22*$noticeScale,0)
        foreach ($line in @(
            @{ Text='本项目为玩家制作的非官方本地版，原作及相关素材版权归各自权利人所有。'; Size=27; Color='#DFE6ED'; Weight='Normal' },
            @{ Text='本项目资源免费获取。若通过付费购买获得，请联系卖家申请退款。'; Size=33; Color='#FFDC9F'; Weight='Bold' }
        )) {
            $text=New-Object Windows.Controls.TextBlock
            $text.Text=$line.Text
            $text.FontFamily=New-Object Windows.Media.FontFamily('Microsoft YaHei UI, Microsoft YaHei, SimSun')
            $text.FontSize=$line.Size*$noticeScale
            $text.FontWeight=$line.Weight
            $text.Foreground=[Windows.Media.BrushConverter]::new().ConvertFromString($line.Color)
            $text.TextAlignment='Center'
            $text.Margin=[Windows.Thickness]::new(0,3*$noticeScale,0,3*$noticeScale)
            [void]$copy.Children.Add($text)
        }
        $notice.Child=$copy
        [Windows.Controls.Canvas]::SetLeft($notice,($canvas.Width-$notice.Width)*.5)
        [Windows.Controls.Canvas]::SetTop($notice,$bitmap.PixelHeight+5*$noticeScale)
        [void]$canvas.Children.Add($notice)

        $view=New-Object Windows.Controls.Viewbox
        $view.Child=$canvas
        $window.Content=$view

        # The art is informational while the original launcher retains ownership.
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class BnsmSplashWindow
{
    [DllImport("user32.dll", SetLastError=true)] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll", SetLastError=true)] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    public static void MakePassive(IntPtr handle)
    {
        const int ExtendedStyle = -20;
        SetWindowLong(handle, ExtendedStyle, GetWindowLong(handle, ExtendedStyle) | 0x08000020);
    }
}
'@
        $window.Add_SourceInitialized({
            $interop=New-Object Windows.Interop.WindowInteropHelper($window)
            [BnsmSplashWindow]::MakePassive($interop.Handle)
        })
        $deadline=[DateTime]::UtcNow.AddSeconds(45)
        $minimumVisibleUntil=[DateTime]::UtcNow.AddSeconds(2.6)
        $timer=New-Object Windows.Threading.DispatcherTimer
        $timer.Interval=[TimeSpan]::FromMilliseconds(80)
        $timer.Add_Tick({
            if ($owner.HasExited -or [DateTime]::UtcNow -ge $deadline -or
                ([DateTime]::UtcNow -ge $minimumVisibleUntil -and $event.WaitOne(0))) { $window.Close() }
        })
        if ($owner.HasExited) { return }
        $timer.Start()
        try { [void]$window.ShowDialog() } finally { $timer.Stop() }
    } finally { $owner.Dispose() }
} finally { $event.Dispose() }
