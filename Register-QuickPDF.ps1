[CmdletBinding()]
param([switch] $Remove)

$ErrorActionPreference = 'Stop'
$classes = 'HKCU:\Software\Classes'
$progId = 'QuickPDF.PDF'
$extension = "$classes\.pdf\OpenWithProgids"
$application = "$classes\Applications\QuickPDF.exe"
$capabilities = 'HKCU:\Software\QuickPDF\Capabilities'
$registered = 'HKCU:\Software\RegisteredApplications'

if ($Remove) {
    Remove-ItemProperty -LiteralPath $extension -Name $progId -ErrorAction SilentlyContinue
    Remove-ItemProperty -LiteralPath $registered -Name QuickPDF -ErrorAction SilentlyContinue
    foreach ($key in @("$classes\QuickPDF.PDF", $application, $capabilities)) {
        if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key -Recurse }
    }
} else {
    $exe = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'QuickPDF.exe')).Path
    $command = '"{0}" "%1"' -f $exe
    $icon = '"{0}",0' -f $exe

    foreach ($key in @("$classes\$progId\shell\open\command", "$classes\$progId\DefaultIcon",
                "$application\shell\open\command", "$application\DefaultIcon", "$application\SupportedTypes",
                $extension, "$capabilities\FileAssociations", $registered)) {
        if (-not (Test-Path -LiteralPath $key)) { New-Item -Path $key -Force | Out-Null }
    }
    Set-Item -LiteralPath "$classes\$progId" -Value 'QuickPDF PDF Document'
    Set-Item -LiteralPath "$classes\$progId\shell\open\command" -Value $command
    Set-Item -LiteralPath "$classes\$progId\DefaultIcon" -Value $icon
    Set-Item -LiteralPath "$application\shell\open\command" -Value $command
    Set-Item -LiteralPath "$application\DefaultIcon" -Value $icon
    New-ItemProperty -LiteralPath $application -Name FriendlyAppName -Value QuickPDF -Force | Out-Null
    New-ItemProperty -LiteralPath "$application\SupportedTypes" -Name '.pdf' -Value '' -Force | Out-Null
    New-ItemProperty -LiteralPath $extension -Name $progId -Value '' -Force | Out-Null
    New-ItemProperty -LiteralPath $capabilities -Name ApplicationName -Value QuickPDF -Force | Out-Null
    New-ItemProperty -LiteralPath $capabilities -Name ApplicationDescription -Value 'QuickPDF desktop PDF reader' -Force | Out-Null
    New-ItemProperty -LiteralPath $capabilities -Name ApplicationIcon -Value $icon -Force | Out-Null
    New-ItemProperty -LiteralPath "$capabilities\FileAssociations" -Name '.pdf' -Value $progId -Force | Out-Null
    New-ItemProperty -LiteralPath $registered -Name QuickPDF -Value 'Software\QuickPDF\Capabilities' -Force | Out-Null
}

if (-not ('QuickPdfShell' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class QuickPdfShell {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(uint e, uint f, IntPtr a, IntPtr b);
}
"@
}
[QuickPdfShell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

