param([Parameter(Mandatory)][string]$Archive, [Parameter(Mandatory)][string]$Payload)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (-not ('NbrsArchiveIntegrity' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Security.Cryptography;
public static class NbrsArchiveIntegrity {
    private static readonly uint[] Table = MakeTable();
    private static uint[] MakeTable() {
        var result = new uint[256];
        for (uint i = 0; i < 256; i++) {
            uint value = i;
            for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? (value >> 1) ^ 0xedb88320 : value >> 1;
            result[i] = value;
        }
        return result;
    }
    public static string[] Inspect(Stream stream) {
        using (var hash = SHA256.Create()) {
            var buffer = new byte[1024 * 1024]; uint crc = 0xffffffff; int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) != 0) {
                hash.TransformBlock(buffer, 0, count, buffer, 0);
                for (int i = 0; i < count; i++) crc = Table[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
            }
            hash.TransformFinalBlock(new byte[0], 0, 0);
            return new [] { BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant(), (crc ^ 0xffffffff).ToString("x8") };
        }
    }
}
'@
}
$payloadRoot = [IO.Path]::GetFullPath($Payload).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$expected = @(Get-ChildItem -LiteralPath $payloadRoot -File -Recurse)
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$zip = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
try {
    foreach ($entry in $zip.Entries) {
        if (!$entry.Name) { continue }
        $relative = $entry.FullName.Replace('/', [IO.Path]::DirectorySeparatorChar)
        $source = [IO.Path]::GetFullPath((Join-Path $payloadRoot $relative))
        if (!$source.StartsWith($payloadRoot, [StringComparison]::OrdinalIgnoreCase) -or !$seen.Add($source) -or
            !(Test-Path -LiteralPath $source -PathType Leaf) -or (Get-Item -LiteralPath $source).Length -ne $entry.Length) {
            throw "ZIP inventory / path / length mismatch: $($entry.FullName)"
        }
        $stream = $entry.Open()
        try { $inspection = [NbrsArchiveIntegrity]::Inspect($stream) } finally { $stream.Dispose() }
        if ($inspection[0] -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()) {
            throw "ZIP content mismatch: $($entry.FullName)"
        }
        if ($entry.PSObject.Properties['Crc32'] -and $inspection[1] -ne $entry.Crc32.ToString('x8')) {
            throw "ZIP CRC32 mismatch: $($entry.FullName)"
        }
    }
    if ($seen.Count -ne $expected.Count) { throw 'ZIP contains missing or extra files.' }
    Write-Host "Verified ZIP: $($seen.Count) files match payload (SHA256 / length; CRC32 metadata when exposed by .NET)."
} finally { $zip.Dispose() }
