<#
.SYNOPSIS
    Builds (optional), generates the SFX executable, verifies all 3 release files,
    prepares release notes with SHA-256 checksums, and optionally pushes the tag and
    publishes the GitHub Release (with manual confirmation).

.EXAMPLE
    pwsh -File scripts\publish-release.ps1 -DryRun
    pwsh -File scripts\publish-release.ps1 -Build
    pwsh -File scripts\publish-release.ps1 -NotesFile my-notes.md -Yes
#>
param(
    [switch]$Build,
    [switch]$DryRun,
    [switch]$Yes,
    [string]$NotesFile = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    # 1. Read version from Directory.Build.props
    [xml]$props = Get-Content "Directory.Build.props"
    $version = $props.Project.PropertyGroup.Version.Trim()
    $tag = "v$version"

    Write-Host "=== KaloZip Release Helper ($tag) ===" -ForegroundColor Cyan

    $portableDir = Join-Path $root "dist\KaloZip-$tag-win-x64-portable"
    $portableZip = Join-Path $root "dist\KaloZip-$tag-win-x64-portable.zip"
    $installerExe = Join-Path $root "dist\KaloZip-Setup-$tag.exe"
    $sfxExe = Join-Path $root "dist\KaloZip-$tag-win-x64-sfx.exe"

    # 2. Build portable folder, portable ZIP, and Inno Setup installer if requested or missing
    if ($Build -or -not (Test-Path $portableDir) -or -not (Test-Path $portableZip) -or -not (Test-Path $installerExe)) {
        Write-Host "`n[1/5] Running build-installer.ps1..." -ForegroundColor Yellow
        & (Join-Path $PSScriptRoot "build-installer.ps1")
        if ($LASTEXITCODE -ne 0) { throw "build-installer.ps1 failed." }
    }
    else {
        Write-Host "`n[1/5] Using existing portable & installer artifacts for $tag." -ForegroundColor Green
    }

    # 3. Generate standalone SFX executable from the portable folder using bundled engine\7z.exe + 7z.sfx
    Write-Host "`n[2/5] Generating SFX executable ($sfxExe)..." -ForegroundColor Yellow
    $sevenZip = Join-Path $root "engine\7z.exe"
    $sfxStub = Join-Path $root "engine\7z.sfx"
    if (-not (Test-Path $sevenZip) -or -not (Test-Path $sfxStub)) {
        throw "Bundled engine\7z.exe or engine\7z.sfx not found."
    }

    $temp7z = Join-Path $root "dist\.tmp-$tag.7z"
    if (Test-Path $temp7z) { Remove-Item $temp7z -Force }
    if (Test-Path $sfxExe) { Remove-Item $sfxExe -Force }

    try {
        Push-Location $portableDir
        & $sevenZip a -t7z -mx=7 -m0=lzma2 -ms=on $temp7z "*" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "7z.exe failed to pack portable folder." }
        Pop-Location

        # Concatenate stub + 7z payload -> standalone SFX .exe
        $outStream = [System.IO.File]::Create($sfxExe)
        try {
            $stubBytes = [System.IO.File]::OpenRead($sfxStub)
            try { $stubBytes.CopyTo($outStream) } finally { $stubBytes.Dispose() }

            $payloadBytes = [System.IO.File]::OpenRead($temp7z)
            try { $payloadBytes.CopyTo($outStream) } finally { $payloadBytes.Dispose() }
        }
        finally {
            $outStream.Dispose()
        }
    }
    finally {
        if (Test-Path $temp7z) { Remove-Item $temp7z -Force -ErrorAction SilentlyContinue }
        if ((Get-Location).Path -ne $root) { Pop-Location }
    }

    # 4. Verify all 3 release files exist & compute SHA-256 checksums
    Write-Host "`n[3/5] Verifying all 3 release files..." -ForegroundColor Yellow
    $files = @($portableZip, $sfxExe, $installerExe)
    $rows = @()
    foreach ($file in $files) {
        if (-not (Test-Path $file)) {
            throw "Missing release artifact: $file"
        }

        $info = Get-Item $file
        if ($info.Length -le 0) {
            throw "Release artifact is empty: $file"
        }

        $hash = (Get-FileHash $file -Algorithm SHA256).Hash
        $sizeMb = "{0:N2} MB" -f ($info.Length / 1MB)
        Write-Host ("  OK  {0,-44} {1,9}   SHA256: {2}" -f $info.Name, $sizeMb, $hash) -ForegroundColor Green
        $rows += [pscustomobject]@{
            Name   = $info.Name
            Size   = $sizeMb
            Sha256 = $hash
            Path   = $file
        }
    }

    # 5. Prepare pre-built release notes
    Write-Host "`n[4/5] Preparing release notes..." -ForegroundColor Yellow
    $notesOut = Join-Path $root "dist\release-notes-$tag.md"
    if ($NotesFile -and (Test-Path $NotesFile)) {
        $notesBody = (Get-Content -LiteralPath $NotesFile -Raw -Encoding UTF8).Trim()
    }
    else {
        $recentCommits = git log -n 8 --pretty=format:"- %s"
        $notesBody = @"
## What's New in KaloZip $tag

$($recentCommits -join "`n")

## Release Assets & SHA-256 Checksums

| File | Size | SHA-256 |
| :--- | ---: | :--- |
$($rows | ForEach-Object { "| ``$($_.Name)`` | $($_.Size) | ``$($_.Sha256)`` |" } | Out-String | ForEach-Object { $_.TrimEnd() })

- **Portable ZIP:** Extract anywhere and run ``KaloZip.App.exe`` — no installation required.
- **SFX EXE:** Self-extracting standalone package (no KaloZip or 7-Zip needed to unpack).
- **Setup EXE:** Per-user installer (no administrator privileges required).
"@
    }

    Set-Content -LiteralPath $notesOut -Value $notesBody -Encoding UTF8
    Write-Host "  Saved release notes: $notesOut" -ForegroundColor Green

    if ($DryRun) {
        Write-Host "`n[5/5] Dry run complete — nothing was committed, tagged, or pushed." -ForegroundColor Cyan
        Write-Host "Review the notes file above, then re-run without -DryRun when ready."
        return
    }

    # 6. Manual confirmation before pushing tag / creating GitHub release
    Write-Host "`n[5/5] Ready to push tag '$tag' and publish release to GitHub." -ForegroundColor Cyan
    if (-not $Yes) {
        $answer = Read-Host "Proceed? [y/N]"
        if ($answer -notin @("y", "Y", "yes", "YES")) {
            Write-Host "Aborted — all 3 release files and notes are still ready in dist\." -ForegroundColor Yellow
            return
        }
    }

    # Ensure tag exists and push branch + tag
    git tag -f $tag
    git push origin main
    if ($LASTEXITCODE -ne 0) { throw "git push origin main failed." }
    git push origin $tag --force
    if ($LASTEXITCODE -ne 0) { throw "git push origin $tag failed." }

    # Publish via GitHub CLI (gh) if available (also check default install path in case PATH wasn't refreshed yet)
    $ghCmd = Get-Command "gh" -ErrorAction SilentlyContinue
    $ghPath = if ($ghCmd) { $ghCmd.Source } elseif (Test-Path "C:\Program Files\GitHub CLI\gh.exe") { "C:\Program Files\GitHub CLI\gh.exe" } else { $null }
    if ($ghPath) {
        Write-Host "Uploading 3 assets with GitHub CLI..." -ForegroundColor Yellow
        # Pass relative paths so '#' in parent directory names (e.g. '05.C#') is not parsed as a gh asset label separator.
        $relFiles = $files | ForEach-Object { [System.IO.Path]::GetRelativePath($root, $_) }
        $relNotes = [System.IO.Path]::GetRelativePath($root, $notesOut)
        & $ghPath release create $tag @relFiles --title "KaloZip $tag" --notes-file $relNotes
        if ($LASTEXITCODE -ne 0) {
            throw "gh release create failed. (If the release already exists, edit it on GitHub or delete it first.)"
        }
        Write-Host "`nRelease $tag published successfully!" -ForegroundColor Green
    }
    else {
        Write-Host ""
        Write-Host "Tag '$tag' has been pushed to GitHub!" -ForegroundColor Green
        Write-Host "GitHub CLI (gh) is not installed, so attach the 3 files manually:" -ForegroundColor Yellow
        Write-Host "  https://github.com/limbo666/KaloZip/releases/new?tag=$tag"
        Write-Host "  Files:"
        foreach ($f in $files) { Write-Host "    - $f" }
        Write-Host "  Notes file: $notesOut"
        Write-Host "Tip: Install GitHub CLI once with 'winget install --id GitHub.cli' + 'gh auth login' for full one-command uploads."
    }
}
finally {
    Pop-Location
}
