# 通用故障诊断脚本（示例）。由 diagnostics.cmd 调用，报告写到桌面。
# 只读取本机信息，不修改系统；不要在本文件里使用中文弯引号，Windows PowerShell 会把它当成字符串引号。
param(
    [string]$ReportName = 'diagnostics-report.txt'
)

# 读屏和其他辅助软件的进程名（不含 .exe）。示例默认留空，按需填写，例如：
#     $ScreenReaderProcesses = @('YourScreenReader', 'YourReader')
# 留空时报告里只写一行说明，不扫描任何进程。
$ScreenReaderProcesses = @()

$ErrorActionPreference = 'Continue'
$lines = New-Object System.Collections.Generic.List[string]

function Add-Line([string]$text = '') {
    $lines.Add($text)
}

function Add-Section([string]$title) {
    Add-Line ''
    Add-Line ('== ' + $title + ' ==')
}

function Add-Command([string]$title, [scriptblock]$body) {
    Add-Section $title
    try {
        $result = & $body 2>&1
        if ($null -eq $result -or ($result | Measure-Object).Count -eq 0) {
            Add-Line '(no output)'
        } else {
            foreach ($item in @($result)) { Add-Line ([string]$item) }
        }
    } catch {
        Add-Line ('ERROR: ' + $_.Exception.Message)
    }
}

$appRoot = Split-Path -Parent $PSScriptRoot
$desktop = [Environment]::GetFolderPath('Desktop')
$reportPath = Join-Path $desktop $ReportName

Add-Line 'a11y-installer diagnostics report'
Add-Line ('Generated: ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz'))
Add-Line ('Computer: ' + $env:COMPUTERNAME + '   User: ' + $env:USERNAME)
Add-Line ('App folder: ' + $appRoot)
Add-Line ('Report: ' + $reportPath)

Add-Command 'Operating system' {
    $os = Get-CimInstance Win32_OperatingSystem
    'Caption: ' + $os.Caption
    'Version: ' + $os.Version
    'Build: ' + $os.BuildNumber
    'Architecture: ' + $os.OSArchitecture
    'Last boot: ' + $os.LastBootUpTime
    'System drive: ' + $os.SystemDrive
}

Add-Command 'Runtime' {
    'PowerShell: ' + $PSVersionTable.PSVersion
    '.NET: ' + [Environment]::Version
    $ndp = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue
    if ($ndp) {
        '.NET Framework Release: ' + $ndp.Release
        '.NET Framework Version: ' + $ndp.Version
    } else {
        '.NET Framework v4 registry key not found'
    }
}

Add-Command 'Installer marker' {
    $marker = Join-Path $appRoot '.a11y-installer.json'
    if (Test-Path -LiteralPath $marker) {
        Get-Content -LiteralPath $marker -Raw
    } else {
        'Marker not found: ' + $marker
    }
}

Add-Command 'Application files (first 300)' {
    $files = Get-ChildItem -LiteralPath $appRoot -Recurse -File -ErrorAction SilentlyContinue |
        Sort-Object FullName | Select-Object -First 300
    'File count shown: ' + @($files).Count
    foreach ($file in $files) {
        '{0}  {1}  {2}' -f $file.Length, $file.LastWriteTime.ToString('yyyy-MM-dd HH:mm'), $file.FullName
    }
}

Add-Command 'Sound devices' {
    Get-CimInstance Win32_SoundDevice |
        Select-Object Name, Manufacturer, Status |
        Format-Table -AutoSize | Out-String -Width 200
}

Add-Command 'Screen reader and assistive processes' {
    if ($ScreenReaderProcesses.Count -eq 0) {
        'No process names configured.'
        'Edit $ScreenReaderProcesses at the top of this script and add the process names you need.'
    } else {
        Get-Process -ErrorAction SilentlyContinue |
            Where-Object { $ScreenReaderProcesses -contains $_.ProcessName } |
            Select-Object ProcessName, Id, Path |
            Format-Table -AutoSize | Out-String -Width 200
    }
}

Add-Command 'Display scaling' {
    $desktopKey = 'HKCU:\Control Panel\Desktop'
    $values = Get-ItemProperty -Path $desktopKey -ErrorAction SilentlyContinue
    if ($values) {
        'LogPixels: ' + $values.LogPixels
        'Win8DpiScaling: ' + $values.Win8DpiScaling
    }
    Get-CimInstance Win32_VideoController |
        Select-Object Name, CurrentHorizontalResolution, CurrentVerticalResolution |
        Format-Table -AutoSize | Out-String -Width 200
}

Add-Command 'Recent application errors (7 days, first 20)' {
    $start = (Get-Date).AddDays(-7)
    $events = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2; StartTime = $start } -MaxEvents 20 -ErrorAction Stop
    foreach ($event in $events) {
        '---'
        'Time: ' + $event.TimeCreated
        'Id: ' + $event.Id + '   Provider: ' + $event.ProviderName
        $message = [string]$event.Message
        if ($message.Length -gt 600) { $message = $message.Substring(0, 600) + '...' }
        $message
    }
}

Add-Line ''
Add-Line 'End of report.'

try {
    $lines | Out-File -LiteralPath $reportPath -Encoding utf8
    Write-Host ''
    Write-Host ('Report written: ' + $reportPath)
} catch {
    Write-Host ('Failed to write report: ' + $_.Exception.Message)
    exit 1
}
