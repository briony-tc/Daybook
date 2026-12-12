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

# The agent server goes beside it: an MCP client wants one exe to start, not a build to run.
# An agent keeps that server running, and a running exe can't be overwritten. Stopping it only
# interrupts an agent's tools until its client reconnects; nothing on your pages is lost.
if (Get-Process Daybook.Mcp -ErrorAction SilentlyContinue) {
    Write-Host 'Stopping the running agent server so it can be replaced - reload your agent to reconnect.'
    Get-Process Daybook.Mcp | Stop-Process -Force
}
dotnet publish "$PSScriptRoot\src\Daybook.Mcp" -c Release -o (Join-Path $target 'mcp')
if ($LASTEXITCODE) { throw 'The agent server failed to build. If an agent has it open, quit that and try again.' }

Write-Host 'Done. Search for Daybook in the Start menu.'
Write-Host "Agent server: $(Join-Path $target 'mcp\Daybook.Mcp.exe') - see docs\agent.md to plug one in."
