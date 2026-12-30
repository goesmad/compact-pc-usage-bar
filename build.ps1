param([string] $HardwareMonitorArchive)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework 4.x compiler is required.'
}

$output = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
if (!$HardwareMonitorArchive) {
    $HardwareMonitorArchive = Join-Path $output 'LibreHardwareMonitor-0.9.6.zip'
    if (!(Test-Path -LiteralPath $HardwareMonitorArchive)) {
        $url = 'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip'
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $HardwareMonitorArchive
    }
}
$expectedHash = '086D9F1B5A99E643EDC2CFAAAC16051685B551E4C5AC0B32A57C58C0E529C001'
if ((Get-FileHash -LiteralPath $HardwareMonitorArchive -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'The Libre Hardware Monitor archive failed SHA-256 verification.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($HardwareMonitorArchive)
try {
    foreach ($entry in $archive.Entries) {
        if ($entry.Name -ne $entry.FullName) { continue }
        if ($entry.Name -like '*.dll' -and $entry.Name -notmatch '^(Aga\.|OxyPlot|Microsoft\.Win32\.TaskScheduler)') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $output $entry.Name), $true)
        }
    }
    $config = $archive.GetEntry('LibreHardwareMonitor.exe.config')
    [IO.Compression.ZipFileExtensions]::ExtractToFile($config, (Join-Path $output 'CompactPcUsageBar.exe.config'), $true)
} finally {
    $archive.Dispose()
}

$exe = Join-Path $output 'CompactPcUsageBar.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /win32icon:"$root\assets\gm.ico" /win32manifest:"$root\app.manifest" /out:"$exe" /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:"$output\LibreHardwareMonitorLib.dll" /reference:"$output\HidSharp.dll" @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Get-Item -LiteralPath $exe
