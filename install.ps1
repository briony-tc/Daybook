# Builds Daybook and adds it to your Start menu. Run again to update; your pages are kept.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Daybook'
# Closing the window only tucks Daybook away, so stop it properly. Every change is already saved.
Get-Process Daybook -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $target 'Daybook.exe') | Stop-Process -Force
dotnet publish "$PSScriptRoot\src\Daybook" -c Release -o $target
if ($LASTEXITCODE) { throw 'Build failed. If Daybook is open, quit it from the icon by the clock and try again.' }
$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Programs'))\Daybook.lnk")
$link.TargetPath = Join-Path $target 'Daybook.exe'
$link.WorkingDirectory = $target
$link.Save()
Write-Host 'Done. Search for Daybook in the Start menu.'
