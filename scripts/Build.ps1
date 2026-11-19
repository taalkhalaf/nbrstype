param([switch]$Test, [switch]$Publish, [switch]$SelfContained)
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
        & '.\tests\NbrsType.WindowsTests\bin\Release\net10.0-windows\win-x64\NbrsType.WindowsTests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Windows tests failed' }
    }
    if ($Publish) {
        $flavor = if ($SelfContained) { 'win-x64-self-contained' } else { 'win-x64' }
        $standalone = if ($SelfContained) { 'true' } else { 'false' }
        $output = Join-Path $projectRoot "artifacts\0.1.0\net10\$flavor"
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
