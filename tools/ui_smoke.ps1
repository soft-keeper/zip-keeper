param(
    [string]$Exe = "",
    [string]$Root = ""
)
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
if (-not $Exe) { $Exe = Join-Path $Root "src\ZipKeeper\bin\Debug\net5.0-windows\ZipKeeper.exe" }
$ErrorActionPreference = "Stop"
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class UiNative {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
"@
try { [UiNative]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null } catch {}
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$passed = 0
$failed = 0
function Check([bool]$cond, [string]$name) {
    if ($cond) { $script:passed++; Write-Host "  [PASS] $name" }
    else { $script:failed++; Write-Host "  [FAIL] $name" }
}
function Get-ProcWindows([int]$processId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $processId)
    return $AE::RootElement.FindAll($TS::Children, $cond)
}
function Wait-Window([int]$processId, [string]$nameRegex, [int]$timeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($w in (Get-ProcWindows $processId)) {
            try { if ($w.Current.Name -match $nameRegex) { return $w } } catch {}
        }
        Start-Sleep -Milliseconds 120
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    return $null
}
function Wait-Dialog([int]$processId, [string]$nameRegex, [int]$timeoutMs = 6000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $h = [UiNative]::GetForegroundWindow()
        if ($h -ne [IntPtr]::Zero) {
            try {
                $el = $AE::FromHandle($h)
                if ($el.Current.ProcessId -eq $processId -and $el.Current.Name -match $nameRegex) { return $el }
            } catch {}
        }
        Start-Sleep -Milliseconds 100
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    return $null
}
function Wait-Gone([int]$processId, [string]$nameRegex, [int]$timeoutMs = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $found = $false
        foreach ($w in (Get-ProcWindows $processId)) {
            try { if ($w.Current.Name -match $nameRegex) { $found = $true } } catch {}
        }
        if (-not $found) { return $true }
        Start-Sleep -Milliseconds 120
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    return $false
}
function Find-El($root, [string]$automationId) {
    if ($null -eq $root) { return $null }
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $automationId)
    return $root.FindFirst($TS::Descendants, $c)
}
function Find-ElByName($root, [string]$name) {
    if ($null -eq $root) { return $null }
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    return $root.FindFirst($TS::Descendants, $c)
}
function Find-Button($root, [string]$nameRegex) {
    if ($null -eq $root) { return $null }
    foreach ($e in $root.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        try {
            if ($e.Current.ControlType -eq $CT::Button -and $e.Current.Name -match $nameRegex) { return $e }
        } catch {}
    }
    return $null
}
function Invoke-El($el) {
    if ($null -eq $el) { throw "Cannot invoke null element" }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Set-Text($el, [string]$text) {
    if ($null -eq $el) { throw "Cannot set text on null element" }
    $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
}
function Get-Text($root, [string]$automationId) {
    $el = Find-El $root $automationId
    if ($null -eq $el) { return "" }
    try { return $el.Current.Name } catch { return "" }
}
function Get-ListItem($list, [string]$text) {
    if ($null -eq $list) { return $null }
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $text)
    $matches = $list.FindAll($TS::Descendants, $cond)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach ($m in $matches) {
        $cur = $m
        while ($null -ne $cur) {
            try { if ($cur.Current.ControlType -eq $CT::ListItem -or $cur.Current.ControlType -eq $CT::DataItem) { return $cur } } catch { break }
            $cur = $walker.GetParent($cur)
        }
    }
    return $null
}
function Select-ListItem($list, [string]$text) {
    $item = Get-ListItem $list $text
    if ($null -eq $item) { return $false }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    return $true
}
function Click-El($el) {
    $r = $el.Current.BoundingRectangle
    $x = [int]($r.Left + $r.Width / 2); $y = [int]($r.Top + $r.Height / 2)
    [UiNative]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 90
    [UiNative]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 40
    [UiNative]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
}
function Find-PopupItem([int]$processId, [string]$name) {
    foreach ($w in (Get-ProcWindows $processId)) {
        $m = Find-ElByName $w $name
        if ($null -ne $m) { return $m }
    }
    return $null
}
function Paste-PathToDialog([string]$path) {
    [System.Windows.Forms.Clipboard]::SetText($path)
    Start-Sleep -Milliseconds 180
    [System.Windows.Forms.SendKeys]::SendWait("^v")
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
}
function New-SimplePdf([string]$path) {
    $content = "BT /F1 12 Tf 72 740 Td "
    for ($i = 0; $i -lt 220; $i++) {
        $content += "(PDF compression smoke test line $i - the quick brown fox jumps over the lazy dog.) Tj 0 -12 Td "
    }
    $content += "ET"
    $objects = @(
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
        ("<< /Length " + [Text.Encoding]::ASCII.GetByteCount($content) + " >>" + "`nstream`n" + $content + "`nendstream"),
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
    )
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("%PDF-1.4`n")
    $offsets = @()
    for ($i = 0; $i -lt $objects.Count; $i++) {
        $offsets += [Text.Encoding]::ASCII.GetByteCount($sb.ToString())
        [void]$sb.Append(($i + 1).ToString() + " 0 obj`n" + $objects[$i] + "`nendobj`n")
    }
    $xref = [Text.Encoding]::ASCII.GetByteCount($sb.ToString())
    [void]$sb.Append("xref`n0 " + ($objects.Count + 1) + "`n0000000000 65535 f `n")
    foreach ($o in $offsets) { [void]$sb.Append(("{0:0000000000} 00000 n `n" -f $o)) }
    [void]$sb.Append("trailer`n<< /Size " + ($objects.Count + 1) + " /Root 1 0 R >>`nstartxref`n" + $xref + "`n%%EOF`n")
    [IO.File]::WriteAllText($path, $sb.ToString(), [Text.Encoding]::ASCII)
}
function Capture-Fg([string]$path) {
    Start-Sleep -Milliseconds 250
    $h = [UiNative]::GetForegroundWindow()
    $r = New-Object UiNative+RECT
    [UiNative]::GetWindowRect($h, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
    if ($w -le 0 -or $hh -le 0) { return }
    $bmp = New-Object System.Drawing.Bitmap($w, $hh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $g.Dispose()
    $dir = Split-Path -Parent $path
    if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# ------------------------------------------------------------------ setup
$testDir = Join-Path $Root "_uitest"
if (Test-Path $testDir) { Remove-Item $testDir -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $testDir | Out-Null
$shotDir = Join-Path $Root "screenshots\ui"
New-Item -ItemType Directory -Path $shotDir -Force | Out-Null
$archive = Join-Path $testDir "ui-demo.zip"
Copy-Item (Join-Path $Root "samples\demo.zip") $archive
$settingsPath = Join-Path $env:APPDATA "ZipKeeper\settings.json"
if (Test-Path $settingsPath) { Remove-Item $settingsPath -Force }

Write-Host "Launching app with $archive"
$proc = Start-Process -FilePath $Exe -ArgumentList ('"' + $archive + '"') -PassThru
$procId = $proc.Id
try {
    $main = Wait-Window $procId "ui-demo\.zip - ZipKeeper" 15000
    Check ($null -ne $main) "Main window appears"
    if ($null -eq $main) { throw "Main window not found" }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 9000 -and (Get-Text $main "PathText") -ne "ui-demo.zip") { Start-Sleep -Milliseconds 150 }
    Start-Sleep -Milliseconds 300

    Check ((Get-Text $main "TitleText") -eq "ui-demo.zip - ZipKeeper") "Title shows archive name and ZipKeeper"
    Check ((Get-Text $main "PathText") -eq "ui-demo.zip") "Address bar shows archive root"
    $status = Get-Text $main "StatusText"
    Check ($status -match "^类型: ZIP, 解压后大小: .*压缩比: ") "Status bar shows ZIP stats"
    $list = Find-El $main "DetailsList"
    Check ((Get-ListItem $list "DemoProject") -ne $null) "Root folder DemoProject listed"
    Check ((Get-ListItem $list "..(上层目录)") -ne $null) "Parent row listed"

    # enter folder using keyboard Enter
    Select-ListItem $list "DemoProject" | Out-Null
    Start-Sleep -Milliseconds 250
    $list.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds 600
    Check ((Get-Text $main "PathText") -match "ui-demo\.zip\\DemoProject$") "Enter folder updates path bar"
    Check ((Get-ListItem $list "Assets") -ne $null -and (Get-ListItem $list "README.md") -ne $null) "Folder contents listed"
    $detailsName = Get-Text $main "DetailName"
    Check ($detailsName -eq "ui-demo.zip") "Details panel keeps archive root info when parent row selected"
    Capture-Fg (Join-Path $shotDir "01-folder.png")

    # select a file and inspect details
    Select-ListItem $list "README.md" | Out-Null
    Start-Sleep -Milliseconds 350
    Check ((Get-Text $main "DetailName") -eq "README.md") "Selection updates details name"
    Capture-Fg (Join-Path $shotDir "02-selected.png")

    # search (non-recursive default)
    $search = Find-El $main "SearchBox"
    Set-Text $search "README"
    Start-Sleep -Milliseconds 650
    Check ((Get-Text $main "StatusRightText") -eq "找到 1 个项目") "Search finds README.md in current folder"
    Check ((Get-Text $main "PathText") -match "搜索：README") "Search query shown in path bar"
    Set-Text $search ""
    Start-Sleep -Milliseconds 450

    # switch view via view menu (keyboard: first Down selects 详细信息, second selects 大图标)
    [UiNative]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 200
    $viewBtn = Find-El $main "ViewButton"
    $viewBtn.SetFocus()
    Start-Sleep -Milliseconds 150
    Invoke-El $viewBtn
    Start-Sleep -Milliseconds 500
    [System.Windows.Forms.SendKeys]::SendWait("{DOWN}{DOWN}{ENTER}")
    Start-Sleep -Milliseconds 700
    Capture-Fg (Join-Path $shotDir "03-icons.png")
    $detailsAfter = Find-El $main "DetailsList"
    Check ($null -eq $detailsAfter) "Details grid hidden after switching to large icons"
    $iconList = Find-El $main "IconList"
    Check ($null -ne $iconList) "Icon list shown in large icons view"
    [UiNative]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle) | Out-Null
    $viewBtn = Find-El $main "ViewButton"
    $viewBtn.SetFocus()
    Start-Sleep -Milliseconds 150
    Invoke-El $viewBtn
    Start-Sleep -Milliseconds 500
    [System.Windows.Forms.SendKeys]::SendWait("{DOWN}{ENTER}")
    Start-Sleep -Milliseconds 700
    $list = Find-El $main "DetailsList"
    Check ($null -ne $list -and (Get-ListItem $list "README.md") -ne $null) "Details view restored from view menu"

    # back to root
    Invoke-El (Find-El $main "UpButton")
    Start-Sleep -Milliseconds 500
    Check ((Get-Text $main "PathText") -eq "ui-demo.zip") "Up button returns to archive root"

    # back/forward
    Check ((Find-El $main "BackButton").Current.IsEnabled -eq $true) "Back enabled after navigating"
    Invoke-El (Find-El $main "BackButton")
    Start-Sleep -Milliseconds 500
    Check ((Get-Text $main "PathText").EndsWith("ui-demo.zip\DemoProject")) "Back returns to previous folder"
    Invoke-El (Find-El $main "ForwardButton")
    Start-Sleep -Milliseconds 500
    Check ((Get-Text $main "PathText") -eq "ui-demo.zip") "Forward returns to archive root"

    # toolbox dialog
    Invoke-El (Find-El $main "ToolboxButton")
    $toolbox = Wait-Dialog $procId "工具箱" 6000
    Check ($null -ne $toolbox) "Toolbox dialog opens"
    if ($null -ne $toolbox) {
        Capture-Fg (Join-Path $shotDir "04-toolbox.png")
        $closeBtn = Find-Button $toolbox "^关闭$"
        if ($null -ne $closeBtn) { Invoke-El $closeBtn }
        Start-Sleep -Milliseconds 400
    }

    # new archive dialog
    Invoke-El (Find-El $main "AddButton")
    Start-Sleep -Milliseconds 400
    $newItem = $null
    foreach ($w in (Get-ProcWindows $procId)) {
        $m = Find-ElByName $w "新建压缩包..."
        if ($null -ne $m) { $newItem = $m; break }
    }
    Check ($null -ne $newItem) "Add menu contains 新建压缩包..."
    if ($null -ne $newItem) {
        Invoke-El $newItem
        $newDlg = Wait-Dialog $procId "新建压缩包" 6000
        Check ($null -ne $newDlg) "New archive dialog opens"
        if ($null -ne $newDlg) {
            Capture-Fg (Join-Path $shotDir "05-new.png")
            $cancelBtn = Find-Button $newDlg "^取消$"
            if ($null -ne $cancelBtn) { Invoke-El $cancelBtn }
            Start-Sleep -Milliseconds 350
        }
    }

    # extract selected README.md
    # go into DemoProject and select README
    $list = Find-El $main "DetailsList"
    Select-ListItem $list "DemoProject" | Out-Null
    Start-Sleep -Milliseconds 200
    $list.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    Start-Sleep -Milliseconds 500
    Select-ListItem $list "README.md" | Out-Null
    Start-Sleep -Milliseconds 250
    Invoke-El (Find-El $main "ExtractButton")
    $extractDlg = Wait-Dialog $procId "解压到" 6000
    Check ($null -ne $extractDlg) "Extract dialog opens"
    if ($null -ne $extractDlg) {
        Capture-Fg (Join-Path $shotDir "06-extract.png")
        $dest = Join-Path $testDir "extract-out"
        Set-Text (Find-El $extractDlg "DestinationBox") $dest
        Start-Sleep -Milliseconds 200
        Invoke-El (Find-Button $extractDlg "^开始解压$")
        $extractedFile = Join-Path $dest "DemoProject\README.md"
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while (-not (Test-Path $extractedFile) -and $sw.ElapsedMilliseconds -lt 8000) { Start-Sleep -Milliseconds 150 }
        Check (Test-Path $extractedFile) "UI extraction writes selected file to disk"
        Start-Sleep -Milliseconds 500
        Check (-not (Test-Path (Join-Path $dest "DemoProject\Config\settings.json"))) "Unselected file not extracted"
    }
    Capture-Fg (Join-Path $shotDir "07-after-extract.png")

    # search again and ensure clearing restores the folder listing
    $search = Find-El $main "SearchBox"
    Set-Text $search "settings"
    Start-Sleep -Milliseconds 600
    $list = Find-El $main "DetailsList"
    Check ((Get-ListItem $list "Assets") -eq $null) "Non-recursive search hides non-matching entries"
    Set-Text $search ""
    Start-Sleep -Milliseconds 500
    Check ((Get-ListItem (Find-El $main "DetailsList") "README.md") -ne $null) "Clearing search restores folder listing"

    # hide and show sidebar
    Invoke-El (Find-El $main "HideSidebarButton")
    Start-Sleep -Milliseconds 350
    $showBtn = Find-El $main "ShowSidebarButton"
    Check ($null -ne $showBtn -and -not $showBtn.Current.IsOffscreen) "Sidebar hide shows restore tab"
    Capture-Fg (Join-Path $shotDir "08-sidebar-hidden.png")
    Invoke-El $showBtn
    Start-Sleep -Milliseconds 350

    # rename README.md -> START_HERE.md using F2
    $list = Find-El $main "DetailsList"
    Select-ListItem $list "README.md" | Out-Null
    Start-Sleep -Milliseconds 250
    $list.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait("{F2}")
    $renameDlg = Wait-Dialog $procId "重命名" 6000
    Check ($null -ne $renameDlg) "Rename dialog opens from F2"
    if ($null -ne $renameDlg) {
        Capture-Fg (Join-Path $shotDir "09-rename.png")
        Set-Text (Find-El $renameDlg "ValueBox") "START_HERE.md"
        Start-Sleep -Milliseconds 150
        Invoke-El (Find-Button $renameDlg "^重命名$")
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt 6000) {
            Start-Sleep -Milliseconds 200
            $list = Find-El $main "DetailsList"
            if ((Get-ListItem $list "START_HERE.md") -ne $null) { break }
        }
        Check ((Get-ListItem (Find-El $main "DetailsList") "START_HERE.md") -ne $null) "Renamed file appears in archive list"
    }

    # delete START_HERE.md
    $list = Find-El $main "DetailsList"
    Select-ListItem $list "START_HERE.md" | Out-Null
    Start-Sleep -Milliseconds 250
    Invoke-El (Find-El $main "DeleteButton")
    $confirmDlg = Wait-Dialog $procId "删除压缩包内容" 6000
    Check ($null -ne $confirmDlg) "Delete confirmation dialog opens"
    if ($null -ne $confirmDlg) {
        Capture-Fg (Join-Path $shotDir "10-delete-confirm.png")
        Invoke-El (Find-Button $confirmDlg "^删除$")
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt 6000) {
            Start-Sleep -Milliseconds 200
            $list = Find-El $main "DetailsList"
            if ((Get-ListItem $list "START_HERE.md") -eq $null) { break }
        }
        Check ((Get-ListItem (Find-El $main "DetailsList") "START_HERE.md") -eq $null) "Deleted file no longer listed"
    }

    # add a file to the open archive through the native file picker
    $addedSource = Join-Path $testDir "added.txt"
    Set-Content -Path $addedSource -Value "added by UI smoke test" -Encoding UTF8
    Invoke-El (Find-El $main "AddButton")
    Start-Sleep -Milliseconds 450
    $addFileItem = Find-PopupItem $procId "添加文件到压缩包..."
    Check ($null -ne $addFileItem) "Add menu contains 添加文件到压缩包..."
    if ($null -ne $addFileItem) {
        Invoke-El $addFileItem
        Start-Sleep -Milliseconds 900
        Paste-PathToDialog $addedSource
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $foundAdded = $false
        while ($sw.ElapsedMilliseconds -lt 8000) {
            Start-Sleep -Milliseconds 250
            $dl = Find-El $main "DetailsList"
            if ($null -ne $dl -and (Get-ListItem $dl "added.txt") -ne $null) { $foundAdded = $true; break }
        }
        Check $foundAdded "Added file appears in archive after picker flow"
        Capture-Fg (Join-Path $shotDir "10b-after-add.png")
    }

    # advanced search: recursive whole-archive search
    [UiNative]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 200
    $advBtn = Find-El $main "AdvancedSearchButton"
    $advBtn.SetFocus()
    Start-Sleep -Milliseconds 150
    Invoke-El $advBtn
    Start-Sleep -Milliseconds 450
    [System.Windows.Forms.SendKeys]::SendWait("{DOWN}{ENTER}")
    Start-Sleep -Milliseconds 400
    $search = Find-El $main "SearchBox"
    Set-Text $search "settings"
    Start-Sleep -Milliseconds 700
    $recursiveList = Find-El $main "DetailsList"
    $recursiveTexts = @()
    if ($null -ne $recursiveList) {
        foreach ($e in $recursiveList.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            try { if ($e.Current.ControlType -eq $CT::Text) { $recursiveTexts += $e.Current.Name } } catch {}
        }
    }
    Check (($recursiveTexts -join "|") -match "Config/settings\.json") "Recursive search returns nested settings.json"
    Check ((Get-Text $main "StatusRightText") -eq "找到 1 个项目") "Recursive search status shows one result"
    Capture-Fg (Join-Path $shotDir "10c-recursive-search.png")
    Set-Text $search ""
    Start-Sleep -Milliseconds 450
    # toggle recursive off again
    [UiNative]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle) | Out-Null
    $advBtn = Find-El $main "AdvancedSearchButton"
    $advBtn.SetFocus(); Start-Sleep -Milliseconds 150
    Invoke-El $advBtn; Start-Sleep -Milliseconds 450
    [System.Windows.Forms.SendKeys]::SendWait("{DOWN}{ENTER}")
    Start-Sleep -Milliseconds 400

    # toolbox -> test archive
    Invoke-El (Find-El $main "ToolboxButton")
    $toolbox = Wait-Dialog $procId "工具箱" 6000
    Check ($null -ne $toolbox) "Toolbox opens for archive test"
    if ($null -ne $toolbox) {
        $testCard = Find-Button $toolbox "测试压缩包"
        Check ($null -ne $testCard) "Toolbox has test archive card"
        if ($null -ne $testCard) {
            Click-El $testCard
            $testDone = Wait-Dialog $procId "测试完成" 12000
            Check ($null -ne $testDone) "Archive test completes and shows result dialog"
            if ($null -ne $testDone) {
                Capture-Fg (Join-Path $shotDir "10d-test-complete.png")
                $okBtn = Find-Button $testDone "^确定$"
                if ($null -ne $okBtn) { Invoke-El $okBtn }
                Start-Sleep -Milliseconds 400
            }
        }
    }

    # menu -> settings dialog
    Invoke-El (Find-El $main "MenuButton")
    Start-Sleep -Milliseconds 400
    $settingsItem = $null
    foreach ($w in (Get-ProcWindows $procId)) {
        $m = Find-ElByName $w "设置..."
        if ($null -ne $m) { $settingsItem = $m; break }
    }
    Check ($null -ne $settingsItem) "Hamburger menu shows 设置..."
    if ($null -ne $settingsItem) {
        Invoke-El $settingsItem
        $settingsDlg = Wait-Dialog $procId "设置" 6000
        Check ($null -ne $settingsDlg) "Settings dialog opens"
        if ($null -ne $settingsDlg) {
            Capture-Fg (Join-Path $shotDir "11-settings.png")
            $assocCheck = Find-El $settingsDlg "AssociationCheck"
            $menuCheck = Find-El $settingsDlg "ContextMenuCheck"
            $defaultAppsBtn = Find-El $settingsDlg "OpenDefaultAppsButton"
            Check ($null -ne $assocCheck) "Settings dialog has archive association toggle"
            Check ($null -ne $menuCheck) "Settings dialog has context menu toggle"
            Check ($null -ne $defaultAppsBtn) "Settings dialog has default apps settings button"
            $cancelBtn = Find-Button $settingsDlg "^取消$"
            if ($null -ne $cancelBtn) { Invoke-El $cancelBtn }
            Start-Sleep -Milliseconds 350
        }
    }

    # about dialog and Escape-to-close behavior
    Invoke-El (Find-El $main "MenuButton")
    Start-Sleep -Milliseconds 400
    $aboutItem = Find-PopupItem $procId "关于 ZipKeeper..."
    Check ($null -ne $aboutItem) "Menu has About item"
    if ($null -ne $aboutItem) {
        Invoke-El $aboutItem
        $aboutDlg = Wait-Dialog $procId "^关于$" 5000
        Check ($null -ne $aboutDlg) "About dialog opens"
        if ($null -ne $aboutDlg) {
            Capture-Fg (Join-Path $shotDir "11b-about.png")
            Start-Sleep -Milliseconds 250
            [System.Windows.Forms.SendKeys]::SendWait("{ESC}")
            Start-Sleep -Milliseconds 450
            $stillOpen = $false
            try { if ($null -ne (Find-Button $aboutDlg "^确定$")) { $stillOpen = $true } } catch {}
            Check (-not $stillOpen) "Escape closes About dialog"
        }
    }

    # feedback dialog
    Invoke-El (Find-El $main "FeedbackButton")
    $feedbackDlg = Wait-Dialog $procId "^反馈$" 5000
    Check ($null -ne $feedbackDlg) "Feedback dialog opens"
    if ($null -ne $feedbackDlg) {
        Capture-Fg (Join-Path $shotDir "11c-feedback.png")
        $fbClose = Find-Button $feedbackDlg "^关闭$"
        if ($null -ne $fbClose) { Invoke-El $fbClose }
        Start-Sleep -Milliseconds 400
    }

    # image dialog via toolbar
    Invoke-El (Find-El $main "ImageCompressButton")
    $imgDlg = Wait-Dialog $procId "图片压缩" 6000
    Check ($null -ne $imgDlg) "Image compression dialog opens"
    if ($null -ne $imgDlg) {
        Capture-Fg (Join-Path $shotDir "12-image-dialog.png")
        $cancelBtn = Find-Button $imgDlg "^关闭$"
        if ($null -ne $cancelBtn) { Invoke-El $cancelBtn }
        Start-Sleep -Milliseconds 350
    }

    # video dialog via toolbar (bundled FFmpeg, real compression)
    $bundledFfmpeg = Join-Path (Split-Path -Parent $Exe) "Tools\ffmpeg\ffmpeg.exe"
    $videoIn = Join-Path $testDir "smoke-video-in.mp4"
    $videoOut = Join-Path $testDir "smoke-video-out.mp4"
    if (Test-Path $bundledFfmpeg) {
        & $bundledFfmpeg -y -nostdin -hide_banner -loglevel error -f lavfi -i "testsrc=duration=2:size=640x360:rate=30" -f lavfi -i "sine=frequency=440:duration=2" -c:v libx264 -preset ultrafast -b:v 3000k -c:a aac -shortest $videoIn | Out-Null
    }
    Check (Test-Path $videoIn) "Generated smoke video with bundled FFmpeg"
    Invoke-El (Find-El $main "VideoCompressButton")
    $vidDlg = Wait-Dialog $procId "视频压缩" 6000
    Check ($null -ne $vidDlg) "Video compression dialog opens"
    if ($null -ne $vidDlg) {
        Capture-Fg (Join-Path $shotDir "13-video-dialog.png")
        if (Test-Path $videoIn) {
            Set-Text (Find-El $vidDlg "InputBox") $videoIn
            Start-Sleep -Milliseconds 350
            Set-Text (Find-El $vidDlg "OutputBox") $videoOut
            Start-Sleep -Milliseconds 200
            Invoke-El (Find-Button $vidDlg "^开始压缩$")
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not (Test-Path $videoOut) -and $sw.ElapsedMilliseconds -lt 20000) { Start-Sleep -Milliseconds 250 }
            Check (Test-Path $videoOut) "UI video compression produces output file"
            if (Test-Path $videoOut) {
                Check ((Get-Item $videoOut).Length -lt (Get-Item $videoIn).Length) "UI compressed video is smaller than source"
            }
            Start-Sleep -Milliseconds 600
            Capture-Fg (Join-Path $shotDir "13b-video-done.png")
        }
        $cancelBtn = Find-Button $vidDlg "^关闭$"
        if ($null -ne $cancelBtn) { Invoke-El $cancelBtn }
        Start-Sleep -Milliseconds 450
    }

    # pdf dialog via toolbar (bundled qpdf, real compression)
    $pdfIn = Join-Path $testDir "smoke-doc-in.pdf"
    $pdfOut = Join-Path $testDir "smoke-doc-out.pdf"
    New-SimplePdf $pdfIn
    Invoke-El (Find-El $main "PdfCompressButton")
    $pdfDlg = Wait-Dialog $procId "PDF 压缩" 6000
    Check ($null -ne $pdfDlg) "PDF compression dialog opens"
    if ($null -ne $pdfDlg) {
        Set-Text (Find-El $pdfDlg "InputBox") $pdfIn
        Start-Sleep -Milliseconds 350
        Set-Text (Find-El $pdfDlg "OutputBox") $pdfOut
        Start-Sleep -Milliseconds 200
        Invoke-El (Find-Button $pdfDlg "^开始压缩$")
        $sw = [Diagnostics.Stopwatch]::StartNew()
        while (-not (Test-Path $pdfOut) -and $sw.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 250 }
        Check (Test-Path $pdfOut) "UI PDF compression produces output file"
        if (Test-Path $pdfOut) {
            Check ((Get-Item $pdfOut).Length -lt (Get-Item $pdfIn).Length) "UI compressed PDF is smaller than source"
        }
        Start-Sleep -Milliseconds 500
        Capture-Fg (Join-Path $shotDir "14-pdf-dialog.png")
        $cancelBtn = Find-Button $pdfDlg "^关闭$"
        if ($null -ne $cancelBtn) { Invoke-El $cancelBtn }
        Start-Sleep -Milliseconds 450
    }

    # maximize / restore window
    Invoke-El (Find-El $main "MaximizeButton")
    Start-Sleep -Milliseconds 800
    $maxRect = $main.Current.BoundingRectangle
    $workArea = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    Check ([Math]::Abs($maxRect.Bottom - $workArea.Bottom) -le 24 -and [Math]::Abs($maxRect.Right - $workArea.Right) -le 24) "Maximized window fits the desktop work area"
    Capture-Fg (Join-Path $shotDir "14b-maximized.png")
    Invoke-El (Find-El $main "MaximizeButton")
    Start-Sleep -Milliseconds 800
    $normalRect = $main.Current.BoundingRectangle
    Check ($normalRect.Width -lt $maxRect.Width - 100) "Restore returns window to normal size"

    # create a brand new archive through the dialog and native picker
    $newSource = Join-Path $testDir "new-source.txt"
    Set-Content -Path $newSource -Value "new archive source content" -Encoding UTF8
    Invoke-El (Find-El $main "AddButton")
    Start-Sleep -Milliseconds 450
    $newItem = Find-PopupItem $procId "新建压缩包..."
    Check ($null -ne $newItem) "Add menu has 新建压缩包..."
    if ($null -ne $newItem) {
        Invoke-El $newItem
        $newDlg = Wait-Dialog $procId "新建压缩包" 6000
        Check ($null -ne $newDlg) "New archive dialog opens for creation"
        if ($null -ne $newDlg) {
            $addBtn = Find-Button $newDlg "^添加文件\.\.\.$"
            Check ($null -ne $addBtn) "New archive dialog has 添加文件 button"
            if ($null -ne $addBtn) {
                Click-El $addBtn
                Start-Sleep -Milliseconds 1000
                Paste-PathToDialog $newSource
                Start-Sleep -Milliseconds 700
            }
            Set-Text (Find-El $newDlg "FileNameBox") "ui-created"
            Set-Text (Find-El $newDlg "DirectoryBox") $testDir
            Start-Sleep -Milliseconds 250
            Capture-Fg (Join-Path $shotDir "15-new-filled.png")
            Invoke-El (Find-Button $newDlg "^开始压缩$")
            $createdPath = Join-Path $testDir "ui-created.zip"
            $sw = [Diagnostics.Stopwatch]::StartNew()
            while (-not (Test-Path $createdPath) -and $sw.ElapsedMilliseconds -lt 10000) { Start-Sleep -Milliseconds 200 }
            Check (Test-Path $createdPath) "New archive file created on disk"
            if (Test-Path $createdPath) {
                $sw = [Diagnostics.Stopwatch]::StartNew()
                while ($sw.ElapsedMilliseconds -lt 8000 -and (Get-Text $main "PathText") -ne "ui-created.zip") { Start-Sleep -Milliseconds 200 }
                Check ((Get-Text $main "PathText") -eq "ui-created.zip") "Newly created archive opens automatically"
                $listAfterCreate = Find-El $main "DetailsList"
                Check ((Get-ListItem $listAfterCreate "new-source.txt") -ne $null) "New archive contains added source file"
                Capture-Fg (Join-Path $shotDir "16-created-open.png")
            }
        }
    }

    # close app
    Invoke-El (Find-El $main "CloseButton")
    $exited = $proc.WaitForExit(5000)
    Check $exited "Application closes cleanly"
}
catch {
    Write-Host "UNHANDLED: $($_.Exception.Message)"
    Write-Host $_.ScriptStackTrace
    $failed++
}
finally {
    try { if (-not $proc.HasExited) { $proc.Kill() } } catch {}
}
Write-Host ""
Write-Host "UI smoke result: $passed passed, $failed failed"
if ($failed -gt 0) { exit 1 } else { exit 0 }
