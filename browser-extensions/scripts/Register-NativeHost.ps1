[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$InstallDirectory,
    [ValidateSet('Chrome','Edge','Brave','Firefox')][string[]]$Browsers = @('Chrome','Edge','Brave','Firefox'),
    [switch]$Unregister
)
$ErrorActionPreference = 'Stop'
$extensionRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$installRoot = (Resolve-Path -LiteralPath $InstallDirectory).Path.TrimEnd('\')
$hostPath = Join-Path $installRoot 'nbrstype-browser-host.exe'
$appPath = Join-Path $installRoot 'nbrstype.exe'
if (!(Test-Path -LiteralPath $hostPath -PathType Leaf) -or !(Test-Path -LiteralPath $appPath -PathType Leaf)) { throw 'Select the nbrstype 0.5.1 application folder containing both EXEs.' }
$identity = Get-Content -LiteralPath (Join-Path $extensionRoot 'identity/development.json') -Raw | ConvertFrom-Json
# Verify the real Chromium development identity from its DER public key, rather than accepting an arbitrary allowlist ID.
$hash = [Security.Cryptography.SHA256]::HashData([Convert]::FromBase64String($identity.chromiumPublicKey))
$derivedId = -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
if ($derivedId -cne $identity.chromiumId) { throw 'Chromium public key/ID mismatch.' }
$builtChromium = Get-Content -LiteralPath (Join-Path $extensionRoot 'dist/chromium/manifest.json') -Raw | ConvertFrom-Json
$builtFirefox = Get-Content -LiteralPath (Join-Path $extensionRoot 'dist/firefox/manifest.json') -Raw | ConvertFrom-Json
if ($builtChromium.key -cne $identity.chromiumPublicKey -or $builtFirefox.browser_specific_settings.gecko.id -cne $identity.firefoxId) { throw 'Build/identity mismatch. Run npm run build first.' }
$chromiumManifest = Join-Path $installRoot 'com.nbrstype.keyboard.chromium.development.json'
$firefoxManifest = Join-Path $installRoot 'com.nbrstype.keyboard.firefox.development.json'
$targets = @()
if ($Browsers -contains 'Chrome' -or $Browsers -contains 'Brave') {
    # Brave's Windows Chrome-key lookup is a candidate until a real Hello test proves it on the installed version.
    $targets += @{ Key='Software\Google\Chrome\NativeMessagingHosts\com.nbrstype.keyboard'; Manifest=$chromiumManifest }
}
if ($Browsers -contains 'Edge') { $targets += @{ Key='Software\Microsoft\Edge\NativeMessagingHosts\com.nbrstype.keyboard'; Manifest=$chromiumManifest } }
if ($Browsers -contains 'Firefox') { $targets += @{ Key='Software\Mozilla\NativeMessagingHosts\com.nbrstype.keyboard'; Manifest=$firefoxManifest } }
$views = @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)
$changes = @()
try {
    # Preflight every key before writing any file or registration; do not steal another installation's registration.
    foreach ($view in $views) {
        $hive = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, $view)
        try {
            foreach ($target in $targets) {
                $key = $hive.OpenSubKey($target.Key)
                try { $previous = if ($null -ne $key) { $key.GetValue('') } else { $null } } finally { if ($key) { $key.Dispose() } }
                if ($null -ne $previous -and $previous -ine $target.Manifest) { throw "Registration belongs to another installation: HKCU $view $($target.Key). No changes made." }
            }
        } finally { $hive.Dispose() }
    }
    if (!$Unregister) {
        $specifications = @{}
        foreach ($target in $targets) {
            $manifest = [ordered]@{ name='com.nbrstype.keyboard'; description='nbrstype development 0.1.0'; path=$hostPath; type='stdio' }
            if ($target.Manifest -eq $firefoxManifest) { $manifest.allowed_extensions = @($identity.firefoxId) }
            else { $manifest.allowed_origins = @("chrome-extension://$($identity.chromiumId)/") }
            $specifications[$target.Manifest] = ($manifest | ConvertTo-Json -Depth 4)
        }
        foreach ($manifestPath in $specifications.Keys) {
            if ($PSCmdlet.ShouldProcess($manifestPath, 'Write development native host manifest beside EXE')) {
                [IO.File]::WriteAllText($manifestPath, $specifications[$manifestPath], [Text.UTF8Encoding]::new($false))
            }
        }
    }
    foreach ($view in $views) {
        $hive = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, $view)
        try {
            foreach ($target in $targets) {
                if (!$PSCmdlet.ShouldProcess("HKCU $view $($target.Key)", $(if ($Unregister) { 'Remove matching owned registration' } else { 'Register development native host' }))) { continue }
                if ($Unregister) {
                    $key = $hive.OpenSubKey($target.Key, $true)
                    try { if ($key -and $key.GetValue('') -ieq $target.Manifest) { $key.DeleteValue('', $false) } } finally { if ($key) { $key.Dispose() } }
                    $key = $hive.OpenSubKey($target.Key)
                    try { $empty = $key -and $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0 } finally { if ($key) { $key.Dispose() } }
                    if ($empty) { $hive.DeleteSubKey($target.Key, $false) }
                } else {
                    $key = $hive.CreateSubKey($target.Key)
                    try { $previous = $key.GetValue(''); $key.SetValue('', $target.Manifest, [Microsoft.Win32.RegistryValueKind]::String) } finally { $key.Dispose() }
                    $changes += @{ View=$view; Key=$target.Key; Previous=$previous }
                }
            }
        } finally { $hive.Dispose() }
    }
} catch {
    foreach ($change in $changes) {
        $hive = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, $change.View)
        try {
            $key = $hive.OpenSubKey($change.Key, $true)
            try { if ($null -eq $change.Previous) { $key.DeleteValue('', $false) } else { $key.SetValue('', $change.Previous) } } finally { $key.Dispose() }
        } finally { $hive.Dispose() }
    }
    throw
}
Write-Output $(if ($WhatIfPreference) { 'Preview only: no files or registration were changed.' } elseif ($Unregister) { 'Owned registration removed. Manifest files retained for inspection; remove only when this installation is no longer used.' } else { "Registered development IDs: Chromium $derivedId / Firefox $($identity.firefoxId). Restart nbrstype, then explicitly enable browser integration. Registration alone does not prove a connection." })
