<#
.SYNOPSIS
    模拟用户操作「设置 → 蓝牙和其他设备」页面，连接 / 断开已配对的蓝牙音频设备。

.DESCRIPTION
    执行流程：
      0. 环境自检：若在 PowerShell 7+ 下运行，自动改用 Windows PowerShell 5.1 重跑（UI Automation 依赖 .NET Framework）；
      1. 用 Get-PnpDevice 检查目标蓝牙音频设备是否存在，不存在直接退出；
      2. 打开「设置 → 蓝牙和其他设备」(ms-settings:bluetooth) 并把窗口最大化、置前；
      3. 在「音频」列表里找到目标设备卡片，点击展开；
      4. 读当前状态：出现「断开连接」按钮 = 已连接；出现「连接」按钮 = 已断开；
      5. 按 Action 决定点哪个按钮（默认 Toggle：连接↔断开互切）；
      6. 等待 Windows 生效后重新读回状态并打印结果；
      7. 关闭「设置」窗口（-KeepWindow 可保留），恢复原来的桌面状态。

.PARAMETER DeviceName
    蓝牙音频设备名称，模糊匹配。默认 WF-1000XM5。

    注意：耳机常同时以「鼠标、键盘和笔」(BLE HID) 和「音频」两个实例出现，
    两条卡片的名字完全一样。脚本用 -SectionName 限定只在「音频」分节里选，
    不会误点上面那条键鼠实例。

.PARAMETER SectionName
    分节标题的正则。Settings 的每个分节在 UIA 里就是一个 Group，Name = 标题。
    默认 '音频|Audio'；只有明确要操作键鼠/笔那一条时才改成 '鼠标|Mouse'。

.PARAMETER Action
    Toggle（默认，反状态切换）/ Connect / Disconnect / Query（只查询状态，不点击任何按钮）。

.PARAMETER TimeoutSec
    等待界面元素出现的超时秒数，默认 40。

.PARAMETER WindowTitleRegex
    「设置」窗口标题的正则，默认 ^(设置|Settings)$。

.PARAMETER KeepWindow
    保留「设置」窗口不关闭。默认行为是：不论成功、失败还是 -WhatIf，脚本结束前都会关闭
    「设置」窗口，恢复用户原来的桌面状态。

.EXAMPLE
    .\Toggle-BluetoothAudioDevice.ps1 -DeviceName 'WF-1000XM5'

.EXAMPLE
    .\Toggle-BluetoothAudioDevice.ps1 'WF-1000XM5' -Action Query

.EXAMPLE
    .\Toggle-BluetoothAudioDevice.ps1 'WF-1000XM5' -Action Disconnect -WhatIf

.EXAMPLE
    .\Toggle-BluetoothAudioDevice.ps1 'WF-1000XM5' -KeepWindow   # 保留设置窗口便于人工核对

.EXAMPLE
    # 同名双实例（BLE HID + 音频）的耳机：默认只动「音频」那一节里的那条
    .\Toggle-BluetoothAudioDevice.ps1 'WF-1000XM5' -Action Query

.NOTES
    需要 Windows PowerShell 5.1 (powershell.exe)。Settings 界面语言若为英文，脚本同样兼容
    （Connect / Disconnect）。

    退出码：0 成功；2 设备不存在；3 设置窗口未找到；4 界面里找不到该设备；
            5 无法判定当前状态；6 按钮点击失败；7 设置已打开但蓝牙开关为关闭。
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Position = 0)]
    [string]$DeviceName = 'WF-1000XM5',

    [ValidateSet('Toggle', 'Connect', 'Disconnect', 'Query')]
    [string]$Action = 'Toggle',

    [int]$TimeoutSec = 40,

    [string]$SectionName = '音频|Audio',

    [string]$WindowTitleRegex = '^(设置|Settings)$',

    [switch]$KeepWindow
)

$ErrorActionPreference = 'Stop'

# 按钮文案（中英文双兼容）
$DisconnectNames = @('断开连接', 'Disconnect', '断开')
$ConnectNames    = @('连接', 'Connect')

# ============================================================
# 步骤 0 —— 环境自检：切到 Windows PowerShell 5.1
# ============================================================
if ($PSVersionTable.PSEdition -eq 'Core') {
    $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "找不到 $exe，无法调用 Windows PowerShell 5.1。" }

    Write-Host "检测到 PowerShell $($PSVersionTable.PSVersion) (Core)。" -ForegroundColor Yellow
    Write-Host "UI Automation 需要 .NET Framework，正在改用 Windows PowerShell 5.1 重新运行…" -ForegroundColor Yellow

    $argString = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -DeviceName "{1}" -Action {2} -TimeoutSec {3} -WindowTitleRegex "{4}" -SectionName "{5}"' -f `
        $PSCommandPath, $DeviceName, $Action, $TimeoutSec, $WindowTitleRegex, $SectionName
    if ($WhatIfPreference) { $argString += ' -WhatIf' }
    if ($KeepWindow) { $argString += ' -KeepWindow' }

    $child = Start-Process -FilePath $exe -ArgumentList $argString -Wait -PassThru
    exit $child.ExitCode
}

# ============================================================
# 依赖：UI Automation 程序集 + Win32 P/Invoke
# ============================================================
try {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
}
catch {
    throw "加载 UI Automation 程序集失败：$($_.Exception.Message)"
}

if (-not ('BluetoothAudioUi.Win32' -as [type])) {
    Add-Type -Namespace BluetoothAudioUi -Name Win32 -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)]
public struct POINT { public int X; public int Y; }

[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
[DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, System.UIntPtr dwExtraInfo);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
'@
}

$SW_RESTORE  = 9
$SW_MAXIMIZE = 3
$WM_CLOSE    = 0x0010
$MOUSEEVENTF_LEFTDOWN = 0x0002
$MOUSEEVENTF_LEFTUP   = 0x0004

# ============================================================
# 通用小工具
# ============================================================
function Write-Step { param([string]$Message) Write-Host "==> $Message" -ForegroundColor Cyan }
function Write-Info { param([string]$Message) Write-Host "    $Message" -ForegroundColor Gray }
function Write-Ok   { param([string]$Message) Write-Host "    $Message" -ForegroundColor Green }
function Write-Warn { param([string]$Message) Write-Host "    $Message" -ForegroundColor Yellow }

function Get-AllDescendants {
    param([System.Windows.Automation.AutomationElement]$Root)
    $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                  [System.Windows.Automation.Condition]::TrueCondition)
}

function Test-ElementAlive {
    param($Element)
    try { $null = $Element.Current.Name; return $true } catch { return $false }
}

function Click-ScreenPoint {
    param([System.Windows.Rect]$Rect)
    if ($Rect.Width -le 1 -or $Rect.Height -le 1) { throw '元素没有有效的屏幕坐标（可能在滚动区外）。' }

    $x = [int]($Rect.X + $Rect.Width / 2)
    $y = [int]($Rect.Y + $Rect.Height / 2)

    $old = New-Object BluetoothAudioUi.Win32+POINT
    [void][BluetoothAudioUi.Win32]::GetCursorPos([ref]$old)

    [void][BluetoothAudioUi.Win32]::SetCursorPos($x, $y)
    Start-Sleep -Milliseconds 120
    [BluetoothAudioUi.Win32]::mouse_event($MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [BluetoothAudioUi.Win32]::mouse_event($MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150

    [void][BluetoothAudioUi.Win32]::SetCursorPos($old.X, $old.Y)
}

function Invoke-Element {
    <# 优先用 UI Automation 模式点击，全部不支持时退回鼠标点击 #>
    param([System.Windows.Automation.AutomationElement]$Element)

    # 先把元素滚进可视区域（列表比较长时有用）
    $pat = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$pat)) {
        try { $pat.ScrollIntoView() } catch { }
    }

    if ($Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
        $pat.Invoke(); return 'Invoke'
    }
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) {
        $pat.Select(); return 'Select'
    }
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
        $pat.Toggle(); return 'Toggle'
    }

    Click-ScreenPoint -Rect $Element.Current.BoundingRectangle
    return 'Mouse'
}

# ============================================================
# 步骤 1 —— 检查蓝牙音频设备是否存在
# ============================================================
Write-Step "检查蓝牙音频设备：$DeviceName"

$btDevices = @()
try {
    $btDevices = @(Get-PnpDevice -Class Bluetooth -ErrorAction SilentlyContinue |
        Where-Object { $_.Status -eq 'OK' -and $_.DeviceID -match 'BTHENUM' })
}
catch {
    Write-Warn "Get-PnpDevice 执行异常：$($_.Exception.Message)"
}

$matched = @($btDevices | Where-Object { $_.FriendlyName -and $_.FriendlyName -like "*$DeviceName*" })

if ($btDevices.Count -eq 0) {
    Write-Warn '没有任何处于 OK 状态的 BTHENUM 蓝牙设备。'
}

if ($matched.Count -eq 0) {
    Write-Host "未找到蓝牙设备 '$DeviceName'（可能未配对、已删除，或蓝牙开关关闭）。脚本退出。" -ForegroundColor Red
    exit 2
}

$matched | Select-Object FriendlyName, Status, DeviceID | Format-Table -AutoSize | Out-String | Write-Host
# 主设备（去掉 Avrcp 传输 这类子节点）用于展示
$matchedMain = @($matched | Where-Object { $_.FriendlyName -notmatch 'Avrcp|Avdtp|Handsfree|音频接收器' })
if ($matchedMain.Count -gt 0) {
    Write-Ok "设备存在：$($matchedMain[0].FriendlyName)  ($($matchedMain[0].Status))"
}

# 顺带看一眼音频功能实例（耳机常同时有 BLE HID 与音频两个实例，用于确认不是只找到 HID）
try {
    $media = @(Get-PnpDevice -Class MEDIA -ErrorAction SilentlyContinue |
        Where-Object { $_.FriendlyName -and $_.FriendlyName -like "*$DeviceName*" })
    $ep = @(Get-PnpDevice -Class AudioEndpoint -ErrorAction SilentlyContinue |
        Where-Object { $_.FriendlyName -and $_.FriendlyName -like "*$DeviceName*" })
    Write-Info ("音频功能实例：MEDIA={0} 个，AudioEndpoint={1} 个" -f $media.Count, $ep.Count)
    if (($media.Count + $ep.Count) -eq 0) {
        Write-Warn '没有找到该设备的音频功能实例，可能只配对了 BLE HID（键鼠）通道，或音频服务未就绪。'
    }
}
catch { }

# ============================================================
# 步骤 2 —— 打开「蓝牙和其他设备」并最大化
# ============================================================
Write-Step '打开「设置 → 蓝牙和其他设备」并最大化窗口'

if ($Action -eq 'Query' -or $Action -eq 'Connect' -or $Action -eq 'Disconnect' -or $Action -eq 'Toggle') {
    Start-Process 'ms-settings:bluetooth'
}

function Get-SettingsWindow {
    param([string]$TitleRegex)

    $desktop = [System.Windows.Automation.AutomationElement]::RootElement
    $children = $desktop.FindAll([System.Windows.Automation.TreeScope]::Children,
                                 [System.Windows.Automation.Condition]::TrueCondition)
    $found = $null
    foreach ($w in $children) {
        try {
            if ($w.Current.ControlType.ProgrammaticName -ne 'ControlType.Window') { continue }
            $proc = Get-Process -Id $w.Current.ProcessId -ErrorAction SilentlyContinue
            if (-not $proc) { continue }
            if ($proc.ProcessName -notmatch 'SystemSettings|ApplicationFrameHost|Settings') { continue }
            $name = $w.Current.Name
            if ($name -match $TitleRegex -or $name -match '蓝牙|Bluetooth') { $found = $w; break }
        }
        catch { }
    }
    return $found
}

function Show-SettingsWindow {
    param([System.Windows.Automation.AutomationElement]$Window)

    $hwnd = [IntPtr]$Window.Current.NativeWindowHandle
    if ($hwnd -eq [IntPtr]::Zero) { return }

    if ([BluetoothAudioUi.Win32]::IsIconic($hwnd)) {
        [void][BluetoothAudioUi.Win32]::ShowWindow($hwnd, $SW_RESTORE)
        Start-Sleep -Milliseconds 300
    }
    [void][BluetoothAudioUi.Win32]::ShowWindow($hwnd, $SW_MAXIMIZE)   # 最大化
    [void][BluetoothAudioUi.Win32]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 300

    # 前台锁定兜底：用 WScript.Shell.AppActivate 激活到前台
    if ([BluetoothAudioUi.Win32]::GetForegroundWindow() -ne $hwnd) {
        try {
            $wsh = New-Object -ComObject WScript.Shell
            [void]$wsh.AppActivate([int]$Process.GetProcessById($Window.Current.ProcessId).Id)
        }
        catch { }
    }
}

function Close-SettingsWindow {
    <#
      关闭「设置」窗口（最大化状态同样适用）。
      优先用 UIA 的 WindowPattern.Close()，失败再 PostMessage(WM_CLOSE)，
      元素已失效时退回按进程名 CloseMainWindow()。
      -KeepWindow 时只提示、不关闭。
    #>
    param([System.Windows.Automation.AutomationElement]$Window)

    if ($KeepWindow) {
        Write-Info '已保留「设置」窗口（-KeepWindow）。'
        return
    }

    if ($Window) {
        try {
            $pat = $null
            if ($Window.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$pat)) {
                $pat.Close()
                Start-Sleep -Milliseconds 600
                Write-Info '已关闭「设置」窗口。'
                return
            }
        }
        catch { }

        try {
            $hwnd = [IntPtr]$Window.Current.NativeWindowHandle
            if ($hwnd -ne [IntPtr]::Zero) {
                [void][BluetoothAudioUi.Win32]::PostMessage($hwnd, $WM_CLOSE, [IntPtr]::Zero, [IntPtr]::Zero)
                Start-Sleep -Milliseconds 600
                Write-Info '已关闭「设置」窗口。'
                return
            }
        }
        catch { }
    }

    # 元素已失效（窗口被刷新/重建）时的兜底
    try {
        $procs = @(Get-Process -Name SystemSettings -ErrorAction SilentlyContinue)
        if ($procs.Count -eq 0) { return }
        foreach ($p in $procs) { [void]$p.CloseMainWindow() }
        Start-Sleep -Milliseconds 600
        Write-Info '已关闭「设置」窗口。'
    }
    catch {
        Write-Warn "关闭「设置」窗口失败：$($_.Exception.Message)"
    }
}

function Exit-Script {
    <# 统一出口：先关窗口，再按指定退出码退出 #>
    param([int]$Code = 0)
    Close-SettingsWindow -Window $script:win
    exit $Code
}

$win = $null
$deadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $deadline) {
    $win = Get-SettingsWindow -TitleRegex $WindowTitleRegex
    if ($win) { break }
    Start-Sleep -Milliseconds 500
}

if (-not $win) {
    Write-Host "在 $TimeoutSec 秒内没有找到「设置」窗口。脚本退出。" -ForegroundColor Red
    exit 3
}

Show-SettingsWindow -Window $win
Write-Ok "设置窗口已打开并最大化：$($win.Current.Name)"
Start-Sleep -Milliseconds 800   # 等页面渲染完

# ============================================================
# 步骤 3 —— 在页面里定位目标设备卡片
# ============================================================
function Get-AncestorSection {
    <#
      向上找分节标题。Windows「设置」里每个分节就是一个 Group，Name 正好是标题
      （「鼠标、键盘和笔」「音频」「其他设备」…），所以靠祖先链就能判断
      某个设备卡片属于哪一节——这是区分同名双实例（HID / 音频）的关键。

      返回 @{ Nearest = 最近的带名字分组标题（给人看）; Matched = 命中 -SectionName 的标题（用于筛选） }
    #>
    param(
        [System.Windows.Automation.AutomationElement]$Element,
        [string]$Pattern
    )

    $nearest = $null
    $matched = $null
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $p = $walker.GetParent($Element)
    for ($i = 0; $i -lt 8 -and $p; $i++) {
        try {
            $n  = $p.Current.Name
            $ct = $p.Current.ControlType.ProgrammaticName
            if ($n -and $ct -match 'Group|Custom|Pane') {
                if (-not $nearest) { $nearest = $n }
                if (-not $matched -and $n -match $Pattern) { $matched = $n }
            }
        }
        catch { }
        $p = $walker.GetParent($p)
    }
    return @{ Nearest = $nearest; Matched = $matched }
}

function Get-DeviceCandidates {
    <# 收集所有「名字包含目标名」的行级卡片，并标注它属于哪个分节 #>
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [string]$Name
    )

    $list = New-Object System.Collections.ArrayList
    foreach ($el in (Get-AllDescendants -Root $Root)) {
        try { $n = $el.Current.Name } catch { continue }
        if ([string]::IsNullOrWhiteSpace($n)) { continue }
        if ($n -notlike "*$Name*") { continue }

        # 只留行级容器；剔除卡片里的内层 Text（否则会抓到 82x20 的小文字块）
        $ct = $el.Current.ControlType.ProgrammaticName
        if ($ct -notmatch 'ListItem|Group|Button|Custom|Pane') { continue }

        try { $r = $el.Current.BoundingRectangle } catch { continue }
        if ($r.Width -lt 200 -or $r.Height -lt 24) { continue }

        $sec = Get-AncestorSection -Element $el -Pattern $SectionName
        [void]$list.Add([pscustomobject]@{
            Element = $el
            Name    = $n
            Section = $sec.Matched                                   # 命中目标分节时才非空
            Label   = if ($sec.Nearest) { $sec.Nearest } else { '(无分节)' }
            Rect    = $r
            Area    = [double]$r.Width * [double]$r.Height
        })
    }
    return $list
}

function Select-DeviceNode {
    <#
      在候选里挑目标：
        1. 优先只要「属于 -SectionName 指定分节」的（同名时这一条能直接删掉错的那条）；
        2. 同分节里取面积最大的那张（整行卡片比里面的小块更适合点击）。
      若一条都不在目标分节，退回旧行为（面积最大）并给出警告。
    #>
    param($Candidates)

    if ($Candidates.Count -eq 0) { return $null }

    $inSection = @($Candidates | Where-Object { $_.Section })
    if ($inSection.Count -gt 0) {
        return ($inSection | Sort-Object -Property Area -Descending | Select-Object -First 1)
    }

    return ($Candidates | Sort-Object -Property Area -Descending | Select-Object -First 1)
}

function Get-ButtonsByName {
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [string[]]$Names
    )
    $found = New-Object System.Collections.ArrayList
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $buttons = $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    foreach ($b in $buttons) {
        try { $n = $b.Current.Name } catch { continue }
        if ([string]::IsNullOrWhiteSpace($n)) { continue }
        foreach ($want in $Names) {
            if ($n.Trim() -eq $want) { [void]$found.Add($b); break }
        }
    }
    return $found
}

function Test-AncestorContains {
    param($Element, $Target, [int]$Depth = 6)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $p = $walker.GetParent($Element)
    for ($i = 0; $i -lt $Depth -and $p; $i++) {
        try { if ($p.Equals($Target)) { return $true } } catch { }
        $p = $walker.GetParent($p)
    }
    return $false
}

function Find-DeviceButton {
    <#
      只在「目标设备自己」附近挑按钮。
      旧版在整窗找第一个「连接/断开连接」，页面上任意别的设备（或同名 HID 卡片）
      的按钮都会被误抓，导致点错设备 / 状态判错。
    #>
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [System.Windows.Automation.AutomationElement]$DeviceNode,
        [string[]]$Names
    )

    $all = Get-ButtonsByName -Root $Root -Names $Names
    if ($all.Count -eq 0) { return $null }
    if ($all.Count -eq 1) { return $all[0] }

    # 1) 祖先链里包含目标卡片（展开面板与卡片在同一容器时最准）
    foreach ($b in $all) {
        if (Test-AncestorContains -Element $b -Target $DeviceNode) { return $b }
    }

    # 2) 几何最近：横向与卡片重叠、纵向在卡片附近 400px 内
    try { $dr = $DeviceNode.Current.BoundingRectangle } catch { return $null }
    $best = $null; $bestDist = [double]::MaxValue
    foreach ($b in $all) {
        try {
            $br = $b.Current.BoundingRectangle
            if ($br.Width -le 1 -or $br.Height -le 1) { continue }
            $bx = $br.X + $br.Width / 2
            $by = $br.Y + $br.Height / 2
            if ($bx -lt ($dr.X - 40) -or $bx -gt ($dr.X + $dr.Width + 40)) { continue }
            $dy = [math]::Abs($by - ($dr.Y + $dr.Height / 2))
            if ($dy -gt 400) { continue }
            if ($dy -lt $bestDist) { $bestDist = $dy; $best = $b }
        }
        catch { }
    }
    return $best
}

Write-Step "在「$SectionName」分节里定位设备：$DeviceName"

$cands  = @()
$picked = $null
$node   = $null
$deadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $deadline) {
    $cands  = @(Get-DeviceCandidates -Root $win -Name $DeviceName)
    $picked = Select-DeviceNode -Candidates $cands
    if ($picked) { $node = $picked.Element; break }
    Start-Sleep -Milliseconds 600
}

if (-not $node) {
    Write-Host "界面里找不到 '$DeviceName' 的卡片。请确认「蓝牙」开关已打开，且设备已完成配对。脚本退出。" -ForegroundColor Red
    Exit-Script -Code 4
}

# 同名多实例时把每条都打出来，方便复测时核对点了哪一条
if ($cands.Count -gt 1) {
    Write-Info "页面上有 $($cands.Count) 个名字含 '$DeviceName' 的行，按分节筛选如下："
    foreach ($c in $cands) {
        $mark = if ($c.Element.Equals($node)) { '  -> 选中' } else { '         ' }
        $sec  = $c.Label
        Write-Info ("{0} 分节={1}  Y={2}  {3}x{4}  Name={5}" -f $mark, $sec, [int]$c.Rect.Y, [int]$c.Rect.Width, [int]$c.Rect.Height, $c.Name)
    }
}

if (-not $picked.Section) {
    Write-Warn "没有卡片落在「$SectionName」分节里（界面语言不同？），已退回按面积选择，可能选到同名 HID 实例。"
    Write-Warn "可用 -SectionName 指定分节，例如 -SectionName '鼠标|Mouse'。"
}

$rect = $node.Current.BoundingRectangle
Write-Ok ("已定位到设备卡片：{0}（分节={1}，ControlType={2}，位置 {3},{4} 尺寸 {5}x{6}）" -f `
    $node.Current.Name, $picked.Label, $node.Current.ControlType.ProgrammaticName,
    [int]$rect.X, [int]$rect.Y, [int]$rect.Width, [int]$rect.Height)

# ============================================================
# 步骤 4 —— 展开卡片并确定是「已连接」还是「已断开」
# ============================================================
function Get-DeviceState {
    <#
      展开设备卡片（必要时点两次：卡片已展开时第一次点击是收起），
      然后根据出现的按钮判断状态。
      返回 @{ State = 'Connected' | 'Disconnected'; Button = <按钮元素> } 或 $null
    #>
    param(
        [System.Windows.Automation.AutomationElement]$Root,
        [System.Windows.Automation.AutomationElement]$DeviceNode,
        [string]$DeviceName,
        [int]$MaxTries = 3,
        [int]$WaitSec = 8
    )

    for ($try = 1; $try -le $MaxTries; $try++) {
        # 先直接看一眼（卡片可能已经是展开状态）
        $d = Find-DeviceButton -Root $Root -DeviceNode $DeviceNode -Names $DisconnectNames
        if ($d) { return @{ State = 'Connected'; Button = $d } }
        $c = Find-DeviceButton -Root $Root -DeviceNode $DeviceNode -Names $ConnectNames
        if ($c) { return @{ State = 'Disconnected'; Button = $c } }

        if (-not (Test-ElementAlive $DeviceNode)) {
            $again = Select-DeviceNode -Candidates @(Get-DeviceCandidates -Root $Root -Name $DeviceName)
            if (-not $again) { return $null }
            $DeviceNode = $again.Element
        }

        try { [void](Invoke-Element -Element $DeviceNode) } catch { }
        Write-Info "点击设备卡片（第 $try 次）以展开操作按钮…"

        $end = (Get-Date).AddSeconds($WaitSec)
        while ((Get-Date) -lt $end) {
            Start-Sleep -Milliseconds 350
            $d = Find-DeviceButton -Root $Root -DeviceNode $DeviceNode -Names $DisconnectNames
            if ($d) { return @{ State = 'Connected'; Button = $d } }
            $c = Find-DeviceButton -Root $Root -DeviceNode $DeviceNode -Names $ConnectNames
            if ($c) { return @{ State = 'Disconnected'; Button = $c } }
        }
    }
    return $null
}

Write-Step '展开设备卡片并读取当前状态'

$info = Get-DeviceState -Root $win -DeviceNode $node -DeviceName $DeviceName
if (-not $info) {
    Write-Host "无法判定 '$DeviceName' 的当前状态（没有找到「连接/断开连接」按钮）。脚本退出。" -ForegroundColor Red
    Exit-Script -Code 5
}

$currentState = $info.State
$stateText = if ($currentState -eq 'Connected') { '已连接' } else { '已断开' }
Write-Ok "当前状态：$stateText"

# ============================================================
# 步骤 5 —— 决定点哪个按钮
# ============================================================
$targetAction = $Action
if ($Action -eq 'Toggle') {
    $targetAction = if ($currentState -eq 'Connected') { 'Disconnect' } else { 'Connect' }
}

if ($Action -eq 'Query') {
    Write-Host ''
    Write-Host "查询完成：$DeviceName 当前为【$stateText】。" -ForegroundColor Green
    Exit-Script -Code 0
}

if (($targetAction -eq 'Connect'    -and $currentState -eq 'Connected') -or
    ($targetAction -eq 'Disconnect' -and $currentState -eq 'Disconnected')) {
    Write-Host ''
    Write-Host "$DeviceName 已经是【$stateText】状态，无需操作。" -ForegroundColor Green
    Exit-Script -Code 0
}

$verb = if ($targetAction -eq 'Disconnect') { '断开连接' } else { '连接' }
$targetButton = $info.Button

if (-not $targetButton -or -not (Test-ElementAlive $targetButton)) {
    $names = if ($targetAction -eq 'Disconnect') { $DisconnectNames } else { $ConnectNames }
    $targetButton = Find-DeviceButton -Root $win -DeviceNode $node -Names $names
}
if (-not $targetButton) {
    Write-Host "没有找到「$verb」按钮。脚本退出。" -ForegroundColor Red
    Exit-Script -Code 6
}

Write-Step "执行操作：点击「$verb」"

if (-not $PSCmdlet.ShouldProcess("$DeviceName（当前 $stateText）", $verb)) {
    Write-Host ''
    Write-Host "（-WhatIf 模式）本应点击「$verb」，实际未执行。" -ForegroundColor Yellow
    Exit-Script -Code 0
}

try {
    $how = Invoke-Element -Element $targetButton
    Write-Ok "已点击「$verb」（方式：$how）"
}
catch {
    Write-Host "点击「$verb」失败：$($_.Exception.Message)" -ForegroundColor Red
    Exit-Script -Code 6
}

# ============================================================
# 步骤 6 —— 等待生效并回读状态
# ============================================================
Write-Step '等待设备状态切换并校验'
Start-Sleep -Seconds 3

$verify = Get-DeviceState -Root $win -DeviceNode $node -DeviceName $DeviceName -MaxTries 3 -WaitSec 10
$expect = if ($targetAction -eq 'Disconnect') { 'Disconnected' } else { 'Connected' }
$expectText = if ($expect -eq 'Connected') { '已连接' } else { '已断开' }

if ($verify -and $verify.State -eq $expect) {
    Write-Host ''
    Write-Host "完成：$DeviceName 现在为【$expectText】。" -ForegroundColor Green
    Exit-Script -Code 0
}

if ($verify) {
    $nowText = if ($verify.State -eq 'Connected') { '已连接' } else { '已断开' }
    Write-Host ''
    Write-Warn "已点击「$verb」，但回读状态为【$nowText】，与预期【$expectText】不一致。"
    Write-Warn '可能是系统仍在切换、设备端拒绝，或 UI 尚未刷新。'
    Exit-Script -Code 0
}

Write-Host ''
Write-Warn "已点击「$verb」，但无法回读状态（卡片可能被收起或界面在刷新）。"
Write-Warn '请人工确认任务栏音量图标中的播放设备是否已切换。'
Exit-Script -Code 0
