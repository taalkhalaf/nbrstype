param([switch]$Test, [switch]$Publish, [switch]$SelfContained, [switch]$Package)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$localDotnet = Join-Path $projectRoot '.build\dotnet10\dotnet.exe'
$taskDotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { (Get-Command dotnet -ErrorAction Stop).Source }
$taskEnvironment = @{}
$taskOverrides = @{
    DOTNET_CLI_HOME = (Join-Path $projectRoot '.build\dotnet-home')
    NUGET_PACKAGES = (Join-Path $projectRoot '.build\nuget')
    APPDATA = (Join-Path $projectRoot '.build\appdata')
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_NOLOGO = '1'
}
if (Test-Path -LiteralPath $localDotnet) { $taskOverrides['DOTNET_ROOT_X64'] = Split-Path -Parent $localDotnet }
foreach ($entry in $taskOverrides.GetEnumerator()) {
    $taskEnvironment[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
    [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
}
Push-Location $projectRoot
try {
    & $taskDotnet restore nbrstype.sln --configfile (Join-Path $projectRoot 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
    & $taskDotnet build nbrstype.sln -c Release --no-restore --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    if ($Test) {
        & '.\tests\NbrsType.Tests\bin\Release\net10.0\NbrsType.Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Core tests failed' }
        & '.\tests\NbrsType.WindowsTests\bin\Release\net10.0-windows10.0.19041.0\win-x64\NbrsType.WindowsTests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Windows tests failed' }
    }
    if ($Package) {
        $output = Join-Path $projectRoot 'artifacts\0.3.0\win-x64-self-contained'
        $configPath = Join-Path $projectRoot 'NuGet.Config'
        & $taskDotnet build src\NbrsType\NbrsType.csproj -c Release -r win-x64 -p:SelfContained=true "-p:RestoreConfigFile=$configPath" -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Self-contained build failed' }
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'QUICKSTART.txt') -Destination $output
        $archiveBase = Join-Path $projectRoot 'artifacts\0.3.0\nbrstype-0.3.0-win-x64-self-contained'
        $archive = "$archiveBase.zip"
        $revision = 1
        while (Test-Path -LiteralPath $archive) { $revision++; $archive = "$archiveBase.$revision.zip" }
        Compress-Archive -Path (Join-Path $output '*') -DestinationPath $archive -CompressionLevel Optimal
        $hash = Get-FileHash -LiteralPath $archive -Algorithm SHA256
        ($hash.Hash.ToLowerInvariant() + '  ' + (Split-Path -Leaf $archive)) | Set-Content -LiteralPath ($archive + '.sha256') -Encoding ASCII
        Write-Host "Ready: $output\nbrstype.exe"
        Write-Host "ZIP: $archive"
    }
    if ($Publish) {
        $flavor = if ($SelfContained) { 'win-x64-self-contained' } else { 'win-x64' }
        $standalone = if ($SelfContained) { 'true' } else { 'false' }
        $output = Join-Path $projectRoot "artifacts\0.3.0\$flavor"
        & $taskDotnet publish src\NbrsType\NbrsType.csproj -c Release -r win-x64 --self-contained $standalone --configfile (Join-Path $projectRoot 'NuGet.Config') -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
        Write-Host "Ready: $output\nbrstype.exe"
    }
}
finally {
    Pop-Location
    foreach ($entry in $taskEnvironment.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
