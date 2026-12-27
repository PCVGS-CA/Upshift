<#
.SYNOPSIS
    Builds Upshift's release files: the installer, the portable zip and the self-update packages.

.DESCRIPTION
    Publishes Release x64 (self-contained) and packs it with Velopack (vpk, pinned in dotnet-tools.json).
    The release workflow (.github/workflows/release.yml) runs this; it can also be run locally for testing:

        powershell -ExecutionPolicy Bypass -File build\package.ps1 -OutDir <folder>

    The version comes from Directory.Build.props and the release notes from its "## [x.y.z]" section in
    CHANGELOG.md. With -Tag vx.y.z-nightly.YYYYMMDD(.N) it's a Nightly of that version, in Velopack's "nightly" channel; its
    notes are the CHANGELOG.md lines added since the last Nightly tag. In -OutDir it leaves:
        Upshift-Setup-x64.exe          the installer (per user, no admin, Start menu shortcut)
        Upshift-Portable-x64.zip       the portable version (no installer; can still update itself)
        Upshift.App-<version>-full.nupkg (and -delta.nupkg when an older release was downloaded into -OutDir first)
        releases.win.json              the update feed the app reads (releases.nightly.json for a Nightly)
        release-notes.md               the notes for the GitHub release
#>
param(
    [string]$OutDir = "releases",
    [string]$PublishDir = "publish",
    # When given (e.g. "v1.0.0" or "v1.0.0-nightly.20261227"), its x.y.z must match the version, or nothing is built.
    [string]$Tag = "",
    # Nightly notes: list what's new since this tag. Empty means the last Nightly tag.
    [string]$NotesSince = "",
    # Local testing only: a different package id (e.g. "Upshift.App.Test"), so the test installer goes into
    # %LocalAppData%\<id> and leaves an installed Upshift alone. Never used for a release.
    [string]$TestPackId = "",
    # Numbered test builds of the next release (e.g. 2 gives "1.3.0-test.2"): each installs over the one before, and the
    # release itself ("1.3.0") installs over all of them, because a pre-release sorts below its release. The notes are
    # the release's "## [x.y.z]" section. Never used for a release.
    [int]$TestBuild = 0
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Must match AppLocations.PackageId in src/Upshift.Core/Services/AppLocations.cs. It decides the install folder
# (%LocalAppData%\Upshift.App), which must never be the data folder (%LocalAppData%\Upshift).
$packId = 'Upshift.App'
$packTitle = 'Upshift'
$shortcuts = 'Desktop,StartMenuRoot'
if ($TestPackId) {
    if ($Tag) { throw "-TestPackId is for local testing only and can't be used with -Tag." }
    if ($TestPackId -notmatch '^Upshift\.App\.[A-Za-z0-9]+$') { throw "-TestPackId must look like 'Upshift.App.Test' (never 'Upshift', the data folder)." }
    $packId = $TestPackId
    # A test install must never touch the real install's Start menu shortcut ("Upshift.lnk"): it gets its own name and
    # no shortcuts at all. (On 2026-10-03 a test install replaced the user's shortcut, which then showed a blank icon.)
    $packTitle = 'Upshift (test build)'
    $shortcuts = 'None'
}

# ---- Icon checks: the release fails rather than ship an exe without Upshift's icon ----
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class UpshiftIconCheck {
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
  public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint count);
}
'@
function Assert-ExeIcon([string]$exe, [string]$what) {
    if (-not (Test-Path $exe)) { throw "Icon check: $what ($exe) is missing." }
    $count = [UpshiftIconCheck]::ExtractIconEx($exe, -1, $null, $null, 0)
    if ($count -lt 1) { throw "Icon check: $what ($exe) has no embedded icon." }
    Write-Host "  icon ok: $what"
}
function Assert-File([string]$path, [string]$what) {
    if (-not (Test-Path $path)) { throw "Icon check: $what is missing ($path)." }
    Write-Host "  icon ok: $what"
}

function Invoke-Checked([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    # Relative to the repo; absolute paths are kept as they are.
    $OutDir = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $OutDir))
    $PublishDir = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $PublishDir))
    $utf8 = New-Object Text.UTF8Encoding $false

    # ---- Version (Directory.Build.props) and tag ----
    $version = (dotnet msbuild src/Upshift.App/Upshift.App.csproj -nologo -getProperty:Version -p:Platform=x64 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+$') {
        throw "Couldn't read an x.y.z version from Directory.Build.props (got '$version')."
    }
    # Nightlies go in Velopack's "nightly" channel (releases.nightly.json): Stable copies read only "win", so they never
    # see one. 1.9.0-nightly.20261227 < 1.9.0-nightly.20261227.2 < 1.9.0-nightly.20261228 < 1.9.0.
    $channel = 'win'
    $baseVersion = $version
    $isNightly = $Tag -match '^v(\d+\.\d+\.\d+)-nightly\.\d{8}(\.\d+)?$'
    if ($isNightly) {
        if ($Matches[1] -ne $version) { throw "The tag '$Tag' isn't a Nightly of $version (Directory.Build.props)." }
        $channel = 'nightly'
        $version = $Tag.Substring(1)
    }
    elseif ($Tag -and $Tag -ne "v$version") {
        throw "The tag '$Tag' doesn't match the version $version in Directory.Build.props. Tag the release 'v$version'."
    }
    if ($TestBuild -ne 0) {
        if ($Tag) { throw "-TestBuild is for test installers only and can't be used with -Tag." }
        if ($TestBuild -lt 1) { throw "-TestBuild must be 1 or more." }
        $version = "$version-test.$TestBuild"
    }
    Write-Host "Upshift $version"

    # ---- Release notes (CHANGELOG.md) ----
    $changelog = [IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md'), $utf8)
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $notes = Join-Path $OutDir 'release-notes.md'
    if ($isNightly) {
        $stable = [regex]::Match($changelog, '(?m)^## \[(\d+\.\d+\.\d+)\]').Groups[1].Value
        if (-not $NotesSince) {
            $NotesSince = git tag --list 'v*-nightly.*' --sort=-version:refname | Where-Object { $_ -ne $Tag } | Select-Object -First 1
        }
        $what = 'since the last Nightly'
        if (-not $NotesSince) { $NotesSince = 'v1.8.0'; $what = 'since Stable' }   # the very first Nightly
        # Through a file: PowerShell would decode git's output with the console's code page.
        $old = Join-Path $OutDir 'changelog-before.md'
        cmd /c "git show ""${NotesSince}:CHANGELOG.md"" > ""$old"""
        if ($LASTEXITCODE -ne 0) { throw "Couldn't read CHANGELOG.md at $NotesSince (are the tags fetched?)." }
        $before = New-Object 'Collections.Generic.HashSet[string]'
        [IO.File]::ReadAllText($old, $utf8) -split "\r?\n" | ForEach-Object { [void]$before.Add($_.Trim()) }
        Remove-Item $old
        # The new "- " lines, under the headings they have there.
        $groups = [ordered]@{}
        $group = 'Changes'
        foreach ($line in $changelog -split "\r?\n") {
            if ($line -match '^### (.+)$') { $group = $Matches[1].Trim() }
            elseif ($line -match '^- ' -and -not $before.Contains($line.Trim())) {
                if (-not $groups.Contains($group)) { $groups[$group] = @() }
                $groups[$group] += $line.TrimEnd()
            }
        }
        $notesText = "**Nightly builds may have bugs.** For the tested version, use [Stable $stable](https://github.com/PCVGS-CA/Upshift/releases/latest).`n`n" +
            "This is $version, on the way to $baseVersion. Stable copies are never offered it; a Nightly updates to later Nightlies and to the finished $baseVersion.`n`n" +
            "## Changes $what ($($NotesSince.TrimStart('v')))`n`n"
        if ($groups.Count -eq 0) { $notesText += 'Small internal changes only.' }
        else { $notesText += (($groups.Keys | ForEach-Object { "### $_`n`n" + ($groups[$_] -join "`n") }) -join "`n`n") }
    }
    else {
        $pattern = '(?ms)^## \[' + [regex]::Escape($baseVersion) + '\][^\n]*\n(.*?)(?=^## |\z)'
        $match = [regex]::Match($changelog, $pattern)
        # A test build of a version that isn't released yet.
        if (-not $match.Success -and $TestBuild) { $match = [regex]::Match($changelog, '(?ms)^## Unreleased / Nightly[^\n]*\n(.*?)(?=^## |\z)') }
        if (-not $match.Success -or -not $match.Groups[1].Value.Trim()) {
            throw "CHANGELOG.md has no '## [$baseVersion]' section with notes."
        }
        $notesText = $match.Groups[1].Value.Trim()
    }
    [IO.File]::WriteAllText($notes, $notesText + "`n", $utf8)

    # ---- Publish Release x64, self-contained ----
    if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
    Invoke-Checked 'dotnet publish' {
        dotnet publish src/Upshift.App/Upshift.App.csproj -nologo -c Release -p:Platform=x64 -r win-x64 --self-contained -o $PublishDir "-p:Version=$version"
    }
    # The exe carries the icon (Explorer, the taskbar fallback); the window loads Assets\Upshift.ico next to it.
    Assert-ExeIcon (Join-Path $PublishDir 'Upshift.exe') 'published Upshift.exe'
    Assert-File (Join-Path $PublishDir 'Assets\Upshift.ico') 'published Assets\Upshift.ico'

    # ---- Pack with Velopack ----
    Invoke-Checked 'dotnet tool restore' { dotnet tool restore }
    Invoke-Checked 'vpk pack' {
        dotnet vpk pack --packId $packId --packVersion $version --packDir $PublishDir --mainExe Upshift.exe `
            --packTitle $packTitle --packAuthors PCVGS --icon src/Upshift.App/Assets/Upshift.ico `
            --releaseNotes $notes --shortcuts $shortcuts --runtime win-x64 --channel $channel --outputDir $OutDir
    }

    # Friendlier names for the two files people download. The update feed doesn't refer to either.
    Move-Item -Force (Join-Path $OutDir "$packId-$channel-Setup.exe") (Join-Path $OutDir 'Upshift-Setup-x64.exe')
    Move-Item -Force (Join-Path $OutDir "$packId-$channel-Portable.zip") (Join-Path $OutDir 'Upshift-Portable-x64.zip')

    # The installer and both exes in the portable zip (Velopack's launcher and the app) have the icon, and the zip and
    # the update package carry Assets\Upshift.ico for the window.
    Assert-ExeIcon (Join-Path $OutDir 'Upshift-Setup-x64.exe') 'Upshift-Setup-x64.exe'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $unzip = Join-Path ([IO.Path]::GetTempPath()) ("upshift-iconcheck-" + [Guid]::NewGuid().ToString('N'))
    try {
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $OutDir 'Upshift-Portable-x64.zip'), $unzip)
        # Velopack names the portable launcher after the title (Upshift.exe for a release).
        Assert-ExeIcon (Join-Path $unzip "$packTitle.exe") "portable zip: $packTitle.exe (launcher)"
        Assert-ExeIcon (Join-Path $unzip 'current\Upshift.exe') 'portable zip: current\Upshift.exe'
        Assert-File (Join-Path $unzip 'current\Assets\Upshift.ico') 'portable zip: current\Assets\Upshift.ico'
    }
    finally {
        if (Test-Path $unzip) { Remove-Item -Recurse -Force $unzip }
    }
    # Velopack adds the channel to the name outside the default one: Upshift.App-1.9.0-nightly.20261227-nightly-full.nupkg.
    $nupkgName = if ($channel -eq 'win') { "$packId-$version-full.nupkg" } else { "$packId-$version-$channel-full.nupkg" }
    $nupkg = Get-ChildItem $OutDir -Filter $nupkgName | Select-Object -First 1
    if (-not $nupkg) { throw "Icon check: $nupkgName is missing." }
    $zip = [IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
    try {
        if (-not ($zip.Entries | Where-Object { $_.FullName -match '(^|/)Assets/Upshift\.ico$' })) { throw "Icon check: Assets/Upshift.ico is missing from $($nupkg.Name)." }
        Write-Host "  icon ok: $($nupkg.Name) has Assets/Upshift.ico"
    }
    finally { $zip.Dispose() }

    # ---- The download files' SHA-256, at the end of the release notes (the notes inside the update package are
    # written before these files exist, so only the GitHub release shows them) ----
    $sums = @('', '### SHA-256', '')
    foreach ($file in 'Upshift-Setup-x64.exe', 'Upshift-Portable-x64.zip') {
        $hash = (Get-FileHash (Join-Path $OutDir $file) -Algorithm SHA256).Hash.ToLowerInvariant()
        $sums += "- ``$file``: ``$hash``"
    }
    [IO.File]::AppendAllText($notes, ($sums -join "`n") + "`n", $utf8)

    Write-Host "Channel: $channel"
    Write-Host "Release files in ${OutDir}:"
    Get-ChildItem $OutDir -File | ForEach-Object { Write-Host ("  {0,-40} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
}
finally {
    Pop-Location
}
