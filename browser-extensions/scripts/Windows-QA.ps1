[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Start','Restore')][string]$Action,
      [string]$InstallDirectory = (Join-Path $PSScriptRoot '../../artifacts/browser-extensions/0.1.0/windows-qa'))
$ErrorActionPreference = 'Stop'
$local = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../.local'))
New-Item -ItemType Directory -Path $local -Force | Out-Null
$snapshot = Join-Path $local 'windows-qa-restore.json'
$qaExecutable = Join-Path (Resolve-Path -LiteralPath $InstallDirectory).Path 'nbrstype.exe'
if (!(Test-Path -LiteralPath $qaExecutable -PathType Leaf)) { throw 'QA application missing.' }
if ($Action -eq 'Start') {
    $running = @(Get-Process nbrstype -ErrorAction SilentlyContinue | Where-Object { !$_.HasExited })
    if ($running | Where-Object Path -EQ $qaExecutable) { Write-Output 'QA app already running.'; return }
    if ($running.Count -gt 1 -or ($running.Count -eq 1 -and $running[0].Path -notmatch '\\nbrstype\\nbrstype\.exe$')) { throw 'Unexpected nbrstype process; no process stopped.' }
    @($running | ForEach-Object { @{ Path=$_.Path } }) | ConvertTo-Json -AsArray | Set-Content -LiteralPath $snapshot -Encoding utf8
    $data = Join-Path $local 'windows-data'
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    @{BrowserIntegrationEnabled=$true; KeyboardFloating=$true; PanelLeft=700; PanelTop=500; PanelWidth=640; PanelHeight=360; KeyboardShortcut='Ctrl+Alt+J'} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $data 'settings.json') -Encoding utf8
    @(@{Id=[guid]::NewGuid().ToString();Title='QA multiline';Content="مرحبًا / Hello 😀`nالسطر الثاني";UpdatedAt='2026-11-23T12:00:00+03:00'}) |
        ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $data 'snippets.json') -Encoding utf8
    foreach ($process in $running) { Stop-Process -Id $process.Id; Wait-Process -Id $process.Id -Timeout 10 -ErrorAction SilentlyContinue; $process.Dispose() }
    Start-Process -FilePath $qaExecutable -ArgumentList @('--data-dir',$data) -WindowStyle Hidden
    Write-Output 'Isolated QA app started; restore it after the test using -Action Restore.'
} else {
    foreach ($process in @(Get-Process nbrstype -ErrorAction SilentlyContinue)) {
        if ($process.Path -ieq $qaExecutable) { Stop-Process -Id $process.Id; Wait-Process -Id $process.Id -Timeout 10 -ErrorAction SilentlyContinue; $process.Dispose() }
    }
    if (Test-Path -LiteralPath $snapshot) {
        $previous = @(Get-Content -LiteralPath $snapshot -Raw | ConvertFrom-Json)
        if (!(Get-Process nbrstype -ErrorAction SilentlyContinue | Where-Object { !$_.HasExited })) {
            foreach ($item in $previous) {
                if ($item.Path -notmatch '\\nbrstype\\nbrstype\.exe$' -or !(Test-Path -LiteralPath $item.Path -PathType Leaf)) { throw 'Recorded original app path is invalid.' }
                $restored = Start-Process -FilePath $item.Path -WindowStyle Hidden -PassThru
                if ($restored.WaitForExit(1000)) { throw 'Original application exited during restore; retry Restore after the QA mutex is released.' }
            }
        }
    }
    Write-Output 'QA instance stopped; the previously running user application was restored when present.'
}
