param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build.ps1') -Publish -SelfContained:$SelfContained
