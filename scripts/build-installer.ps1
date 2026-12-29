# Builds KaloZip portable folder, portable .zip, and Inno Setup installer .exe.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    [xml]$props = Get-Content "Directory.Build.props"
    $version = $props.Project.PropertyGroup.Version.Trim()

    # 1. Stage portable folder
    & (Join-Path $PSScriptRoot "package-portable.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Portable packaging failed." }

    $portableDir = Join-Path $root "dist\KaloZip-v$version-win-x64-portable"
    $portableZip = Join-Path $root "dist\KaloZip-v$version-win-x64-portable.zip"

    # 2. Build portable .zip
    if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
    Compress-Archive -Path "$portableDir\*" -DestinationPath $portableZip -CompressionLevel Optimal

    # 3. Compile Inno Setup installer
    $iscc = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
    if (-not (Test-Path $iscc)) { throw "Inno Setup 6 (ISCC.exe) not found at $iscc" }
    & $iscc "/DMyAppVersion=$version" (Join-Path $PSScriptRoot "KaloZip.iss")
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

    $installerExe = Join-Path $root "dist\KaloZip-Setup-v$version.exe"

    Write-Host ""
    Write-Host "=== KaloZip v$version Release Artifacts ==="
    foreach ($f in @($portableZip, $installerExe)) {
        $info = Get-Item $f
        $hash = (Get-FileHash $f -Algorithm SHA256).Hash
        Write-Host ("{0,-42} {1,6:N2} MB   SHA256: {2}" -f $info.Name, ($info.Length / 1MB), $hash)
    }
    Write-Host "Portable folder ready for SFX creation: $portableDir"
}
finally {
    Pop-Location
}
