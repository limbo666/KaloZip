# Packages KaloZip as a standalone, portable Windows x64 folder in dist\.
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    [xml]$props = Get-Content "Directory.Build.props"
    $version = $props.Project.PropertyGroup.Version.Trim()
    $outDir = Join-Path $root "dist\KaloZip-v$version-win-x64-portable"

    Write-Host "Building KaloZip v$version ($Configuration)..."
    dotnet build KaloZip.slnx -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "Build failed." }

    Write-Host "Staging portable package in $outDir..."
    if (Test-Path $outDir) { Remove-Item -Recurse -Force $outDir }
    New-Item -ItemType Directory -Force $outDir | Out-Null

    Copy-Item "src\KaloZip.App\bin\$Configuration\net8.0-windows\*" $outDir -Recurse -Force
    Copy-Item "src\KaloZip.Cli\bin\$Configuration\net8.0\KaloZip.Cli.exe" $outDir -Force
    Copy-Item "src\KaloZip.Cli\bin\$Configuration\net8.0\KaloZip.Cli.dll" $outDir -Force
    Copy-Item "src\KaloZip.Cli\bin\$Configuration\net8.0\KaloZip.Cli.deps.json" $outDir -Force
    Copy-Item "src\KaloZip.Cli\bin\$Configuration\net8.0\KaloZip.Cli.runtimeconfig.json" $outDir -Force
    Copy-Item "THIRD_PARTY_NOTICES.txt" $outDir -Force
    Copy-Item "KaloZip.png" $outDir -Force

    @"
KaloZip v$version (Portable)
Creator       : Nikos Georgousis
Software firm : Hand Water Pump
Website       : http://www.georgousis.info
Repository    : https://github.com/limbo666/KaloZip

Run KaloZip.App.exe for the desktop UI or KaloZip.Cli.exe for the command line.
The bundled replaceable 7-Zip engine lives inside engine\. No external install needed.
"@ | Set-Content (Join-Path $outDir "README.txt") -Encoding UTF8

    Write-Host "Portable package ready: $outDir"
}
finally {
    Pop-Location
}
