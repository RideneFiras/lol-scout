# Builds LoL Scout, makes it start with Windows, and starts it now.
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.bat"; if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$exe = Join-Path $PSScriptRoot 'LolScout.exe'
$startup = [Environment]::GetFolderPath('Startup')
$w = New-Object -ComObject WScript.Shell
foreach ($lnk in @((Join-Path $startup 'LoL Scout.lnk'), (Join-Path ([Environment]::GetFolderPath('Desktop')) 'LoL Scout.lnk'))) {
    $l = $w.CreateShortcut($lnk); $l.TargetPath = $exe; $l.WorkingDirectory = $PSScriptRoot; $l.Description = 'Show / hide LoL Scout'; $l.Save()
}
Start-Process $exe
Write-Host 'LoL Scout installed: it starts with Windows and lives in the tray (blue "S").' -ForegroundColor Green
