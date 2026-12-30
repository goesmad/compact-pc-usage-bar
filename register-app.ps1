$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'bin\CompactPcUsageBar.exe')
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$shortcutPath = Join-Path $programs 'Compact PC Usage Bar.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exe.FullName
$shortcut.WorkingDirectory = $exe.DirectoryName
$shortcut.IconLocation = $exe.FullName + ',0'
$shortcut.Description = 'Compact desktop overlay for hardware usage and fan speeds'
$shortcut.Save()

$appPaths = 'Software\Microsoft\Windows\CurrentVersion\App Paths'
$appPath = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$appPaths\CompactPcUsageBar.exe")
try {
    $appPath.SetValue('', $exe.FullName, [Microsoft.Win32.RegistryValueKind]::String)
} finally {
    $appPath.Dispose()
}

Get-Item -LiteralPath $shortcutPath
