[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$relateRoot = Join-Path $repoRoot 'relate'
$nativeRoot = Join-Path $repoRoot 'relate-ffi'
$relateProject = Join-Path $relateRoot 'clients/dotnet/src/Relate.Net/Relate.Net.csproj'
$nativeLibrary = Join-Path $nativeRoot 'relate_ffi.dll'
$releaseTag = 'v1.6.0'
$archiveName = 'relate-ffi-x86_64-pc-windows-msvc.tar.gz'
$archivePath = Join-Path ([System.IO.Path]::GetTempPath()) $archiveName
$downloadUrl = "https://github.com/relatedb/relate/releases/download/$releaseTag/$archiveName"

if (-not (Test-Path -LiteralPath $relateProject)) {
    if (Test-Path -LiteralPath $relateRoot) {
        throw "The existing relate directory is incomplete. Move it aside, then rerun this script: $relateRoot"
    }

    git clone --depth 1 --branch $releaseTag https://github.com/relatedb/relate.git $relateRoot
    if ($LASTEXITCODE -ne 0) {
        throw 'Cloning Relate failed.'
    }
}
else {
    Write-Host "Using Relate.Net source at $relateRoot"
}

if (-not (Test-Path -LiteralPath $nativeLibrary)) {
    New-Item -ItemType Directory -Path $nativeRoot -Force | Out-Null
    Write-Host "Downloading Relate native library $releaseTag for Windows x64..."
    Invoke-WebRequest -Uri $downloadUrl -OutFile $archivePath
    & tar.exe -xzf $archivePath -C $nativeRoot
    if ($LASTEXITCODE -ne 0) {
        throw "Extracting $archiveName failed."
    }

    $foundLibrary = Get-ChildItem -LiteralPath $nativeRoot -Filter 'relate_ffi.dll' -File -Recurse | Select-Object -First 1
    if ($null -eq $foundLibrary) {
        throw "The release archive did not contain relate_ffi.dll. Inspect $archivePath and the v1.6.0 release assets."
    }
    if ($foundLibrary.FullName -ne $nativeLibrary) {
        Copy-Item -LiteralPath $foundLibrary.FullName -Destination $nativeLibrary -Force
    }
    Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
}
else {
    Write-Host "Using native library at $nativeLibrary"
}

Write-Host 'Relate toolchain is ready.'
Write-Host "Before building, set: `$env:RelateNativeLibraryPath = `"$nativeLibrary`""
