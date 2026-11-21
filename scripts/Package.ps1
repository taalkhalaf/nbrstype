$ErrorActionPreference = 'Stop'
# Local build + archive only; no deployment, installer, signing, or dotnet publish.
& (Join-Path $PSScriptRoot 'Build.ps1') -Package
