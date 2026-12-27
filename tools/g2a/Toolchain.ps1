# Dot-source from Build.ps1. Use the admitted cache as read-only input.
$ErrorActionPreference = 'Stop'
$root = (Get-Item "$PSScriptRoot/../..").FullName
$package = 'llvm-mingw-20261202-ucrt-x86_64'
$archive = "$root/local/deps/$package.zip"
$archiveHash = '89853CEEAE5863C9E69B13576D0DA910B586AFF5B250A3A4C2951CD71B497158'
$deps = "$root/local/deps"
$bin = "$deps/$package/bin"
if ((Get-FileHash -LiteralPath $archive).Hash -cne $archiveHash) { throw 'Unapproved LLVM archive' }
foreach ($path in "$root/local",$deps) {
    if ((Get-Item -LiteralPath $path).Attributes -band 1024) { throw 'Unexpected dependency link' }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (!(Test-Path -LiteralPath "$deps/$package")) {
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$deps)
}
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $tree = Get-Item -LiteralPath "$deps/$package"
    if ($tree.Attributes -band 1024) { throw 'Unexpected toolchain link' }
    $actual = @(Get-ChildItem -LiteralPath $tree.FullName -Force -Recurse)
    if ($actual.Count + 1 -ne $zip.Entries.Count -or ($actual | Where-Object { $_.Attributes -band 1024 })) {
        throw 'Unexpected toolchain inventory'
    }
    foreach ($entry in $zip.Entries) {
        $path = Join-Path $deps $entry.FullName
        if (!$entry.Name) {
            if (!(Test-Path -LiteralPath $path -PathType Container)) { throw 'Missing directory' }
            continue
        }
        $stream = $entry.Open()
        try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath $path).Hash -cne $hash) { throw "Unexpected tool input $path" }
    }
    "Verified $($zip.Entries.Count) LLVM-MinGW entries against $archiveHash"
} finally { $zip.Dispose() }

