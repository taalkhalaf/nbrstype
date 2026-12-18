param([switch]$Test, [switch]$BrowserTest, [switch]$Publish, [switch]$SelfContained, [switch]$Package, [switch]$Setup, [string]$Compiler)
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
    $projectProps = [xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)
    $release = $projectProps.Project.PropertyGroup.Version
    $releaseRoot = Join-Path $projectRoot "artifacts\$release"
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
    if ($Test -or $BrowserTest) {
        & '.\tests\NbrsType.WindowsTests\bin\Release\net10.0-windows10.0.19041.0\win-x64\NbrsType.WindowsTests.exe' --browser-tests
        if ($LASTEXITCODE -ne 0) { throw 'Browser component tests failed' }
        & '.\tests\NbrsType.WindowsTests\bin\Release\net10.0-windows10.0.19041.0\win-x64\NbrsType.WindowsTests.exe' --session-tests
        if ($LASTEXITCODE -ne 0) { throw 'Browser session tests failed' }
    }
    if ($Package -or $Setup) {
        $output = Join-Path $releaseRoot 'win-x64-self-contained'
        $configPath = Join-Path $projectRoot 'NuGet.Config'
        & $taskDotnet build src\NbrsType.BrowserHost\NbrsType.BrowserHost.csproj -c Release -r win-x64 -p:SelfContained=true "-p:RestoreConfigFile=$configPath" -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Native host self-contained build failed' }
        # WindowsDesktop must be copied last: NetCore contains facade DLLs with shared names.
        & $taskDotnet build src\NbrsType\NbrsType.csproj -c Release -r win-x64 -p:SelfContained=true "-p:RestoreConfigFile=$configPath" -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Self-contained build failed' }
        & (Join-Path $PSScriptRoot 'VerifyRuntimePayload.ps1') -Payload $output -Packages $env:NUGET_PACKAGES
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'QUICKSTART.txt') -Destination $output
        Write-Host "Ready: $output\nbrs.Type.exe"
    }
    if ($Package) {
        $archiveBase = Join-Path $releaseRoot "nbrs.Type-$release-win-x64-self-contained"
        $archive = "$archiveBase.zip"
        $revision = 1
        while (Test-Path -LiteralPath $archive) { $revision++; $archive = "$archiveBase.$revision.zip" }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($output, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
        & (Join-Path $PSScriptRoot 'VerifyArchive.ps1') -Archive $archive -Payload $output
        $hash = Get-FileHash -LiteralPath $archive -Algorithm SHA256
        ($hash.Hash.ToLowerInvariant() + '  ' + (Split-Path -Leaf $archive)) | Set-Content -LiteralPath ($archive + '.sha256') -Encoding ASCII
        Write-Host "ZIP: $archive"
    }
    if ($Setup) {
        if (!$Compiler) {
            $localCompiler = Join-Path $projectRoot '.build\inno-6.7.4\compiler\ISCC.exe'
            $Compiler = if (Test-Path -LiteralPath $localCompiler) { $localCompiler } else {
                (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
            }
        }
        if (!$Compiler) { throw 'Supply the Inno Setup compiler path with -Compiler.' }
        & $Compiler "/DReleaseVersion=$release" "/DPayloadPath=$output" "/O$releaseRoot" (Join-Path $PSScriptRoot 'nbrstype.iss')
        if ($LASTEXITCODE -ne 0) { throw 'Setup compilation failed' }
        $installer = Join-Path $releaseRoot "nbrs.Type-$release-Setup.exe"
        $hash = Get-FileHash -LiteralPath $installer -Algorithm SHA256
        ($hash.Hash.ToLowerInvariant() + '  ' + (Split-Path -Leaf $installer)) | Set-Content -LiteralPath ($installer + '.sha256') -Encoding ASCII
        Write-Host "Setup: $installer"
    }
    if ($Publish) {
        $flavor = if ($SelfContained) { 'win-x64-self-contained' } else { 'win-x64' }
        $standalone = if ($SelfContained) { 'true' } else { 'false' }
        $output = Join-Path $releaseRoot $flavor
        & $taskDotnet publish src\NbrsType.BrowserHost\NbrsType.BrowserHost.csproj -c Release -r win-x64 --self-contained $standalone --configfile (Join-Path $projectRoot 'NuGet.Config') -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Native host publish failed' }
        & $taskDotnet publish src\NbrsType\NbrsType.csproj -c Release -r win-x64 --self-contained $standalone --configfile (Join-Path $projectRoot 'NuGet.Config') -o $output --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
        if ($SelfContained) { & (Join-Path $PSScriptRoot 'VerifyRuntimePayload.ps1') -Payload $output -Packages $env:NUGET_PACKAGES }
        Write-Host "Ready: $output\nbrs.Type.exe"
    }
}
finally {
    Pop-Location
    foreach ($entry in $taskEnvironment.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
