param([Parameter(Mandatory)][string]$Payload, [Parameter(Mandatory)][string]$Packages)
$ErrorActionPreference = 'Stop'
$Packages = [IO.Path]::GetFullPath($Packages)
$Payload = [IO.Path]::GetFullPath($Payload)
$options = (Get-Content -LiteralPath (Join-Path $Payload 'nbrs.Type.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
$expected = @{}
foreach ($framework in $options.includedFrameworks) {
    $package = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $runtimeRoot = Join-Path $Packages "$package/$($framework.version)/runtimes/win-x64"
    foreach ($part in 'native',("lib/" + $options.tfm)) {
        $sourceRoot = Join-Path $runtimeRoot $part
        if (!(Test-Path -LiteralPath $sourceRoot -PathType Container)) { throw "Runtime source missing: $sourceRoot" }
        foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File) {
            if ($file.Extension -notin '.dll','.exe') { continue } # framework metadata JSON is not copied into self-contained apps
            $relative = $file.FullName.Substring($sourceRoot.Length).TrimStart('\','/')
            # includedFrameworks lists NetCore before WindowsDesktop, whose facades must win.
            $expected[$relative] = $file.FullName
        }
    }
}
if (!$expected.Count) { throw 'No self-contained runtime frameworks found.' }
foreach ($relative in $expected.Keys) {
    $destination = Join-Path $Payload $relative
    if (!(Test-Path -LiteralPath $destination -PathType Leaf) -or
        (Get-FileHash -LiteralPath $destination).Hash -ne (Get-FileHash -LiteralPath $expected[$relative]).Hash) {
        throw "Runtime payload mismatch: $relative"
    }
}
Write-Host "Verified runtime payload: $($expected.Count) package files; WindowsDesktop overrides preserved."
