<#
.SYNOPSIS
PicoHex release helper - decide the next version, refresh API baselines, tag.

.DESCRIPTION
Implements the PicoHex version rule:

    <four-digit year>.<x>.<y>

      x bumps when the public API changed (y resets to 0)
      y bumps when it did not
      the year segment is the current year and does not by itself reset x/y
      (pass -ResetOnYearChange for repos that prefer per-year counters)

The public API of every packable project is compared against the committed
baseline in <RepoRoot>/api/<PackageId>.public.txt. A baseline always holds the
surface of the LAST RELEASE, so it is refreshed as part of the release commit.

A release refuses when the committed baselines match this worktree but differ from the
last tag: they were then refreshed before the release, which hides the API delta since
that tag and would ship a y bump where an x bump is due. Restore them first
(git checkout <last-tag> -- api/) so the comparison sees the real delta, or pass
-ForceBaselineDrift to acknowledge the hidden delta and release anyway.

A baseline that did not exist at the last tag is a BOOTSTRAP, not drift - that is every
baseline of the first release after `-Bootstrap`. There is no released surface to compare
against, so it is skipped instead of refusing that release.

A package that was released at the last tag and is no longer packed here is a public API
change - consumers lose it - so the version rule takes its x branch. The API diff cannot
see this on its own: it walks the projects that exist now, so a deleted project never
reaches the comparison.

The API diff cannot see the WIRE. tests/PicoJsonRpc.Tests/Fixtures/wire-v1.ndjson pins
the exact frames the JSON-RPC encoder emits, and WireSnapshotTests fails when they move
- api-surface only reads assemblies, so a pure JSON shape change (identical C# surface,
different bytes on the pipe) would otherwise ship as a y bump with nothing in the
version, the tag or the baseline to announce it. That is how the JSON-RPC 2.0 wire
change went out. So this script prints the snapshot's sha256 as `wire hash` and reports
whether it moved since the last tag. A moved hash WARNS and never blocks: the commit
that carried the new bytes must have a `wire-change:` line, and a consumer pinned to the
old shape (PicoAgent.Binding) must ship in lockstep. The blocking half of the guard is
WireSnapshotTests in the release workflow's verify job, not this script.

The tag is the release trigger: the release workflow gates the publish on a
`verify` job (restore + build, all ten test projects, the version-shape assertion)
and `publish` depends on it through `needs: verify`; only then does it pack every
package at the tag version and publish to NuGet. A version that already exists on
nuget.org now fails the run instead of being skipped.

Releases are cut from the mainline (main): check it out, let its CI finish green, then
tag there. The script refuses to tag any other branch unless -AllowBranch is passed,
because a tag publishes whatever commit it points at - including a feature branch.

.PARAMETER RepoRoot
Repository to release. Defaults to the current directory.

.PARAMETER DryRun
Report the API delta and the next version without writing, committing, or tagging.

.PARAMETER Bootstrap
Create the api/ baselines. Use with -FromTag <tag> (preferred) or -AssumeCurrent.

.PARAMETER FromTag
Bootstrap source revision, e.g. v2026.9.0. Builds that tag in a temporary worktree.

.PARAMETER AssumeCurrent
Bootstrap from the current HEAD instead of a tag. The API delta since the last
release cannot be recovered this way; the next release compares against HEAD.

.PARAMETER BaselineDir
Baseline directory relative to RepoRoot. Default: api

.PARAMETER Push
After tagging, push the branch and the tag (this triggers the release workflow).

.PARAMETER AllowBranch
Release the current branch even though it is not the release mainline. A deliberate
override (e.g. re-tagging a historical commit): the tag still publishes whatever
commit it points at.

.PARAMETER ForceBaselineDrift
Release even though the committed baselines were refreshed over the last release's, which
hides the API delta since that tag. The delta being overridden is printed either way; this
switch is the explicit acknowledgement of it.

.PARAMETER ResetOnYearChange
Reset x and y when the year changes instead of carrying them forward.

.EXAMPLE
# once per repository: seed the baselines from the last release
./scripts/release.ps1 -Bootstrap -FromTag v2026.9.0

.EXAMPLE
# inspect the decision without writing anything (also prints the wire hash)
./scripts/release.ps1 -DryRun

.EXAMPLE
# cut the release from the mainline: refresh baselines, commit, tag, push
git switch main
./scripts/release.ps1 -Push
#>

[CmdletBinding()]
param(
    [string]$RepoRoot = (Get-Location).Path,
    [switch]$DryRun,
    [switch]$Bootstrap,
    [string]$FromTag,
    [switch]$AssumeCurrent,
    [string]$BaselineDir = "api",
    [switch]$Push,
    [switch]$AllowBranch,
    [switch]$ForceBaselineDrift,
    [switch]$ResetOnYearChange,
    # A human statement about the bump, for a breaking change the API diff cannot see (a dropped
    # TargetFramework is the canonical one). 'x' or 'y'; anything else is rejected. This is NOT
    # derived from anything the script measures - see the TFM warning: the script's job is to make
    # the fact visible, the version stays a human decision.
    [ValidateSet("x", "y")]
    [string]$Bump
)

$ErrorActionPreference = "Stop"

# Releases are cut from the mainline; -AllowBranch overrides this deliberately.
$script:ReleaseBranch = "main"

function Write-Step([string]$message) { Write-Host "== $message" -ForegroundColor Cyan }
function Write-Ok([string]$message) { Write-Host "   $message" -ForegroundColor Green }
function Write-Note([string]$message) { Write-Host "   $message" -ForegroundColor Yellow }
function Fail([string]$message) { Write-Host "error: $message" -ForegroundColor Red; exit 2 }

function Invoke-Native([string]$command, [string[]]$arguments) {
    # Native stderr output must not become a terminating error under
    # $ErrorActionPreference='Stop' (git writes progress lines to stderr).
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & $command @arguments 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }
    return [pscustomobject]@{ Output = $output; ExitCode = $exitCode }
}

function Invoke-Git([string[]]$arguments) {
    $result = Invoke-Native "git" (@("-C", $RepoRoot) + $arguments)
    if ($result.ExitCode -ne 0) { throw "git $($arguments -join ' ') failed: $($result.Output)" }
    return $result.Output
}

function Invoke-GitRaw([string[]]$arguments) {
    return Invoke-Native "git" (@("-C", $RepoRoot) + $arguments)
}

function Invoke-Tool([string[]]$arguments) {
    $result = Invoke-Native "dotnet" (@($script:ToolDll) + $arguments)
    $script:ToolExit = $result.ExitCode
    return $result.Output
}

function Get-PackableProjects([string]$root) {
    $srcRoot = Join-Path $root "src"
    if (-not (Test-Path $srcRoot)) { $srcRoot = $root }
    $projects = @()
    foreach ($file in Get-ChildItem -Path $srcRoot -Recurse -Filter *.csproj -File) {
        if ($file.FullName -match "[\\/](obj|bin)[\\/]") { continue }
        [xml]$xml = Get-Content -LiteralPath $file.FullName -Raw
        $propertyGroups = @($xml.Project.PropertyGroup)
        $isPackable = $propertyGroups | ForEach-Object { $_.IsPackable } | Where-Object { $_ } | Select-Object -First 1
        if ("$isPackable".Trim().ToLowerInvariant() -ne "true") { continue }
        $packageId = $propertyGroups | ForEach-Object { $_.PackageId } | Where-Object { $_ } | Select-Object -First 1
        $assemblyName = $propertyGroups | ForEach-Object { $_.AssemblyName } | Where-Object { $_ } | Select-Object -First 1
        if (-not $packageId) { $packageId = $assemblyName }
        if (-not $packageId) { $packageId = [System.IO.Path]::GetFileNameWithoutExtension($file.Name) }
        if (-not $assemblyName) { $assemblyName = $packageId }
        $targetFrameworks = $propertyGroups | ForEach-Object { $_.TargetFrameworks } | Where-Object { $_ } | Select-Object -First 1
        if (-not $targetFrameworks) {
            $targetFrameworks = $propertyGroups | ForEach-Object { $_.TargetFramework } | Where-Object { $_ } | Select-Object -First 1
        }
        if (-not $targetFrameworks) { $targetFrameworks = "net11.0" }
        $projects += [pscustomobject]@{
            Path            = $file.FullName
            Directory       = $file.DirectoryName
            PackageId       = "$packageId".Trim()
            AssemblyName    = "$assemblyName".Trim()
            # The WHOLE set, not [0]. This value is compared against what the last release
            # actually shipped (Test-TfmsChangedSince), and taking only the first element made a
            # multi-targeted project look single-targeted - the same silent downgrade that let the
            # net10.0 removal pass every gate in this repository.
            TargetFramework = (@("$targetFrameworks".Trim() -split ";") |
                    ForEach-Object { $_.Trim() } |
                    Where-Object { $_ } |
                    Sort-Object -Unique) -join ";"
        }
    }
    $duplicateIds = $projects | Group-Object -Property PackageId | Where-Object { $_.Count -gt 1 }
    if ($duplicateIds) {
        Fail "duplicate PackageId across packable projects: $(($duplicateIds | ForEach-Object { $_.Name }) -join ', ')"
    }
    return , $projects
}

function Invoke-Build([string]$root) {
    Write-Step "Building packable projects (Release)"
    $projects = Get-PackableProjects $root
    if ($projects.Count -eq 0) { Fail "no packable projects found under $root" }
    foreach ($project in $projects) {
        $result = Invoke-Native "dotnet" @("build", $project.Path, "-c", "Release", "--nologo")
        if ($result.ExitCode -ne 0) {
            Write-Host ($result.Output -join [Environment]::NewLine)
            throw "build failed: $($project.Path)"
        }
        Write-Ok "built $($project.PackageId)"
    }
}

function Get-Surface([string]$root, [string]$outputDirectory) {
    $surfaces = @{}
    $projects = Get-PackableProjects $root
    foreach ($project in $projects) {
        $assembly = Get-ChildItem -Path (Join-Path $project.Directory "bin/Release") -Recurse -Filter "$($project.AssemblyName).dll" -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch "[\\/](ref|obj)[\\/]" } |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
        if (-not $assembly) {
            Fail "built assembly not found for $($project.PackageId) (bin/Release/**/$($project.AssemblyName).dll)"
        }
        $surfaceFile = Join-Path $outputDirectory "$($project.PackageId).public.txt"
        $null = Invoke-Tool @("dump", $assembly.FullName, "--out", $surfaceFile)
        if ($script:ToolExit -ne 0) { Fail "api dump failed for $($project.PackageId)" }
        $surfaces[$project.PackageId] = $surfaceFile
    }
    return $surfaces
}

function Get-LastTag {
    $result = Invoke-GitRaw @("tag", "--list", "v*", "--sort=-v:refname")
    if ($result.ExitCode -ne 0 -or -not $result.Output) { return "" }
    return @($result.Output)[0].Trim()
}

function Get-ReleasedBaseline([string]$tag, [string]$relativePath) {
    # The baseline as of $tag, or $null when the file did not exist then (new package).
    $result = Invoke-GitRaw @("show", "${tag}:$relativePath")
    if ($result.ExitCode -ne 0) { return $null }
    return (@($result.Output) | ForEach-Object { $_.TrimEnd() }) -join "`n"
}

function Get-ReleasedBaselinePackages([string]$tag, [string]$relativeDirectory) {
    # The package ids whose baseline existed at $tag - i.e. what that release SHIPPED.
    # Comparing that SET with the projects packed today is the only way a deleted package
    # becomes visible: the API diff above walks the projects that still exist, so a
    # package that is gone is not "unchanged", it is simply not looked at.
    $path = $relativeDirectory
    if (-not $path) { $path = "." }
    $result = Invoke-GitRaw @("ls-tree", "--name-only", "-r", $tag, "--", $path)
    if ($result.ExitCode -ne 0) { return @() }
    return @(@($result.Output) |
            ForEach-Object { "$_".Trim() } |
            Where-Object { $_ -like "*.public.txt" } |
            ForEach-Object { [System.IO.Path]::GetFileName($_) -replace '\.public\.txt$', '' } |
            Sort-Object)
}

# The golden WIRE snapshot: the exact frames the JSON-RPC encoder emits, byte for byte
# (T7.7). api/ describes the assembly surface and cannot see the pipe, so this file is
# the only thing that would notice a JSON shape change - and the only thing that can put
# a number on one at release time.
$script:WireSnapshotRelativePath = "tests/PicoJsonRpc.Tests/Fixtures/wire-v1.ndjson"

function Get-WireHash([string]$root) {
    # sha256 of the snapshot as it sits in the worktree - the SAME digest
    # WireSnapshotTests prints when it fails, so the two halves of this guard name the
    # same number. $null when the file is missing (deleted, or a tree predating it).
    $path = Join-Path $root $script:WireSnapshotRelativePath
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Test-WireSnapshotChangedSince([string]$tag) {
    # git compares BLOBs, so this is byte-exact - no line-ending or encoding round trip
    # through PowerShell strings, which is also why the file is marked -text in
    # .gitattributes. Returns: absent | changed | unchanged.
    $atTag = Invoke-GitRaw @("cat-file", "-e", "${tag}:$($script:WireSnapshotRelativePath)")
    if ($atTag.ExitCode -ne 0) { return "absent" }
    $diff = Invoke-GitRaw @("diff", "--quiet", $tag, "--", $script:WireSnapshotRelativePath)
    if ($diff.ExitCode -eq 0) { return "unchanged" }
    if ($diff.ExitCode -eq 1) { return "changed" }
    throw "git diff against $tag failed: $($diff.Output)"
}

# The target frameworks the last release actually SHIPPED, per package, read out of the
# published .nupkg (lib/<tfm>/) rather than out of the csproj. The difference matters for the
# same reason the missing-package rule reads the released baseline set instead of the projects
# that still exist: a csproj is a DECLARATION, the nupkg is what a consumer restores.
#
# Why this has to exist at all: `next-version` takes --api-changed/--last/--year and nothing
# else, and no api/*.public.txt carries a framework, so dropping a TFM is invisible to both.
# v2026.6.x shipped net10.0;net11.0 and the repository then moved to net11.0 alone - an x-bump
# class change (a net10.0 consumer gets NU1202 from restore, not a patch update) that the rule would have
# recorded as "API unchanged". api-surface reads assemblies and compares text; it cannot see a
# package's lib/ folders.
#
# Returns absent | changed | unchanged, deliberately the same three states as
# Test-WireSnapshotChangedSince. Never throws: a feed hiccup, a 404 for a package that did not
# exist yet, or an unreadable archive degrades to "unmeasurable" with the reason, because a
# release must not fail over nuget.org being slow.
function Get-ReleasedLibTfms([string]$tag, [string[]]$packageIds) {
    # Offline switch, for the release script's own tests and for a CI box with no egress: the
    # comparison is already WARN-only and must never block, so "the feed is not reachable" and
    # "we were told not to reach it" deserve the same answer. Tests must not depend on nuget.org
    # being up, and an exact-output assertion must not contain a live HTTP error string.
    if ($env:PICOHEX_RELEASE_NO_FEED -eq "1") {
        return [pscustomobject]@{ State = "unmeasurable"; Shipped = @{}; Reasons = @("feed lookup disabled (PICOHEX_RELEASE_NO_FEED=1)") }
    }
    $version = "$tag" -replace '^v', ''
    $shipped = @{}
    $unmeasurable = @()
    foreach ($packageId in $packageIds) {
        $lower = "$packageId".ToLowerInvariant()
        $url = "https://api.nuget.org/v3-flatcontainer/$lower/$version/$lower.$version.nupkg"
        $archive = Join-Path ([System.IO.Path]::GetTempPath()) "$lower.$version.$([guid]::NewGuid().ToString('N')).nupkg"
        try {
            Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing -TimeoutSec 30 -ErrorAction Stop | Out-Null
        }
        catch {
            $unmeasurable += "${packageId}: $($_.Exception.Message)"
            continue
        }
        try {
            Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
            $zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
            try {
                $tfms = @($zip.Entries |
                        ForEach-Object { $_.FullName } |
                        Where-Object { $_ -like "lib/*/*" -or $_ -like "lib/*/*/*" } |
                        ForEach-Object { ($_ -split "/")[1] } |
                        Where-Object { $_ } |
                        Sort-Object -Unique)
            }
            finally { $zip.Dispose() }
            if ($tfms.Count -eq 0) { $unmeasurable += "${packageId}: no lib/<tfm>/ in the package" }
            else { $shipped[$packageId] = $tfms }
        }
        catch {
            $unmeasurable += "${packageId}: $($_.Exception.Message)"
        }
        finally {
            Remove-Item $archive -Force -ErrorAction SilentlyContinue
        }
    }
    if ($unmeasurable.Count -gt 0) {
        return [pscustomobject]@{ State = "unmeasurable"; Shipped = $shipped; Reasons = $unmeasurable }
    }

    # What `absent` means, and what it deliberately does not: it is returned only when NOT A SINGLE
    # package could be fetched (nothing shipped under these ids at that tag). A repository whose
    # packages ALL carry no lib/<tfm>/ - e.g. a release consisting solely of analyzer/generator
    # packages that ship under analyzers/ instead - lands in $reasons and therefore reports
    # `unmeasurable`, not `absent`. That is intentional: "we looked and the packages have no runtime
    # assets" is a different statement from "there was nothing to look at", and only the second one is
    # a clean absence. PicoInfra is not in that state today (its generators are bundled, not packed
    # standalone), but the distinction is the point of the three states.
    if ($shipped.Count -eq 0) {
        return [pscustomobject]@{ State = "absent"; Shipped = @{}; Reasons = @() }
    }
    return [pscustomobject]@{ State = "measured"; Shipped = $shipped; Reasons = @() }
}

# Compares the TFM set released at $tag with the TFM set packed today, per package.
function Test-TfmsChangedSince([string]$tag, [object[]]$projects) {
    $ids = @($projects | ForEach-Object { $_.PackageId })
    $released = Get-ReleasedLibTfms $tag $ids
    if ($released.State -ne "measured") { return $released }

    $moved = @()
    $compared = 0
    $uncompared = @()
    foreach ($project in $projects) {
        $id = $project.PackageId
        # A package that did not exist at $tag cannot be compared - but "could not compare" must never
        # be reported as "did not change". Skipping it silently is how a wholesale package rename (or an
        # ID refactor) makes every entry `continue`, leaves $moved empty and returns a confident
        # `unchanged`: a false all-clear, the worst failure this guard can have, because it is not an
        # error - it is reassurance.
        if (-not $released.Shipped.ContainsKey($id)) {
            $uncompared += $id
            continue
        }
        $compared++
        $was = @($released.Shipped[$id] | Sort-Object)
        $now = @("$($project.TargetFramework)" -split ";" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object -Unique)
        if (($was -join ",") -ne ($now -join ",")) {
            $moved += "${id}: was $($was -join ', ') -> now $($now -join ', ')"
        }
    }

    $coverage = "$compared/$($projects.Count)"
    if ($compared -eq 0 -and $released.Shipped.Count -gt 0) {
        return [pscustomobject]@{
            State   = "unmeasurable"
            Shipped = $released.Shipped
            Reasons = @("no package id in this release existed at ${tag} (renamed? the two sets are not comparable)")
            Moved   = @()
        }
    }
    if ($moved.Count -eq 0) {
        if ($compared -lt $projects.Count) {
            # Partial coverage: nothing moved among the packages we could look at, but some were never
            # compared. `unchanged` would be a claim about all of them, so it is not available.
            return [pscustomobject]@{
                State   = "unmeasurable"
                Shipped = $released.Shipped
                Reasons = @("only $coverage packages could be compared against ${tag}; not compared: $($uncompared -join ', ')")
                Moved   = @()
            }
        }
        return [pscustomobject]@{ State = "unchanged"; Shipped = $released.Shipped; Reasons = @(); Moved = @(); Coverage = $coverage }
    }
    return [pscustomobject]@{ State = "changed"; Shipped = $released.Shipped; Reasons = @(); Moved = $moved; Coverage = $coverage; Uncompared = $uncompared }
}

# -- locate and build the api-surface tool ------------------------------------

$toolDirectory = Join-Path $PSScriptRoot "api-surface"
if (-not (Test-Path $toolDirectory)) { $toolDirectory = Join-Path $RepoRoot "scripts/api-surface" }
if (-not (Test-Path (Join-Path $toolDirectory "ApiSurface.csproj"))) {
    Fail "api-surface tool not found (looked in '$PSScriptRoot/api-surface' and '$RepoRoot/scripts/api-surface')"
}
$script:ToolDll = Join-Path $toolDirectory "bin/Release/net11.0/picohex-api-surface.dll"
$script:ToolExit = 0

Write-Step "Building api-surface tool"
$toolBuild = Invoke-Native "dotnet" @("build", (Join-Path $toolDirectory "ApiSurface.csproj"), "-c", "Release", "-v", "quiet", "--nologo")
if ($toolBuild.ExitCode -ne 0) {
    Write-Host ($toolBuild.Output -join [Environment]::NewLine)
    Fail "failed to build the api-surface tool"
}

if ([System.IO.Path]::IsPathRooted($BaselineDir)) { $baselineRoot = $BaselineDir }
else { $baselineRoot = Join-Path $RepoRoot $BaselineDir }

$workRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("picohex-release-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$null = New-Item -ItemType Directory -Path $workRoot -Force

try {
    # -- bootstrap mode -------------------------------------------------------
    if ($Bootstrap) {
        if (-not $FromTag -and -not $AssumeCurrent) { Fail "bootstrap needs -FromTag <tag> (preferred) or -AssumeCurrent" }
        $null = New-Item -ItemType Directory -Path $baselineRoot -Force

        if ($FromTag) {
            Write-Step "Bootstrapping baselines from tag $FromTag (temporary worktree)"
            $worktree = Join-Path $workRoot "tag"
            $null = Invoke-Git @("worktree", "add", "--detach", $worktree, $FromTag)
            try {
                Invoke-Build $worktree
                $surfaces = Get-Surface $worktree $baselineRoot
            }
            finally {
                $null = Invoke-GitRaw @("worktree", "remove", "--force", $worktree)
            }
        }
        else {
            Write-Note "-AssumeCurrent: the API delta since the last release cannot be recovered"
            Invoke-Build $RepoRoot
            $surfaces = Get-Surface $RepoRoot $baselineRoot
        }

        foreach ($packageId in ($surfaces.Keys | Sort-Object)) {
            $count = (Get-Content -LiteralPath $surfaces[$packageId] | Measure-Object -Line).Lines
            Write-Ok "$packageId`: $count API lines -> $BaselineDir/$packageId.public.txt"
        }
        Write-Host ""
        Write-Ok "Baselines written. Commit them, then release without -Bootstrap."
        exit 0
    }

    # -- release mode ---------------------------------------------------------
    if (-not (Test-Path $baselineRoot)) {
        Fail "no baselines in $BaselineDir/. Run: ./scripts/release.ps1 -Bootstrap -FromTag <last-tag>"
    }

    $dirtyResult = Invoke-GitRaw @("status", "--porcelain")
    if ($dirtyResult.Output -and -not $DryRun) { Fail "working tree is not clean; commit or stash before releasing" }

    Invoke-Build $RepoRoot

    Write-Step "Comparing the public API against the $BaselineDir baselines"
    $currentSurfaces = Get-Surface $RepoRoot $workRoot
    $changed = $false
    foreach ($packageId in ($currentSurfaces.Keys | Sort-Object)) {
        $baseline = Join-Path $baselineRoot "$packageId.public.txt"
        if (-not (Test-Path $baseline)) {
            Write-Note "$packageId`: no baseline (new package) -> API changed"
            $changed = $true
            continue
        }
        $diff = Invoke-Tool @("diff", $baseline, $currentSurfaces[$packageId])
        $summary = @($diff | Where-Object { $_ -match "^added=\d+ removed=\d+$" })[-1]
        if (-not ($summary -match "added=(\d+) removed=(\d+)")) { Fail "unexpected diff output for $packageId" }
        $added = [int]$Matches[1]
        $removed = [int]$Matches[2]
        if ($added -gt 0 -or $removed -gt 0) {
            $changed = $true
            Write-Note "$packageId`: API changed (+$added / -$removed)"
            $diff | Where-Object { $_ -match "^[+-] " } | ForEach-Object { Write-Host "     $_" -ForegroundColor DarkGray }
        }
        else {
            Write-Ok "$packageId`: API unchanged"
        }
    }

    $lastTag = Get-LastTag

    # -- a package that disappeared is a breaking change ----------------------
    # The diff above walks the projects that exist NOW, so a deleted package cannot appear
    # in it: its baseline simply stops being compared and its stale file is removed at tag
    # time with a note. The release would then go out as a y bump - the version rule's
    # promise that nothing a consumer can observe changed - while one of their packages
    # ceased to exist. So this compares the baseline SET at the last tag (what that release
    # SHIPPED) with the packages packed today: anything released there and missing here is
    # gone, which is an x bump whichever way the baseline file went - deleted with the
    # project, or left behind as an orphan.
    if ($lastTag -and $baselineRoot.StartsWith($RepoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $baselineRelativeDirectory = ($baselineRoot.Substring($RepoRoot.Length).TrimStart('\', '/')) -replace '\\', '/'
        $releasedPackages = Get-ReleasedBaselinePackages -tag $lastTag -relativeDirectory $baselineRelativeDirectory
        $packedNow = @($currentSurfaces.Keys)
        $droppedPackages = @($releasedPackages | Where-Object { $packedNow -notcontains $_ })
        foreach ($packageId in $droppedPackages) {
            $changed = $true
            Write-Note "${packageId}: released at $lastTag but nothing is packed here now -> API changed (the package is gone)"
        }
    }

    # -- a baseline holds the LAST RELEASE's surface --------------------------
    # Baselines that match this worktree but not the last tag were refreshed for unreleased
    # work: the comparison above then reports only what changed since that refresh, so a
    # public-API change slips through as a y bump. v2026.4.7 was mislabelled exactly this
    # way (see docs/specs/rate-limit-policy-design.md, section 8).
    if ($lastTag -and -not $changed -and $baselineRoot.StartsWith($RepoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $refreshed = @()
        $bootstrapPackages = @()
        foreach ($packageId in ($currentSurfaces.Keys | Sort-Object)) {
            $baseline = Join-Path $baselineRoot "$packageId.public.txt"
            if (-not (Test-Path $baseline)) { continue }

            $relative = ($baseline.Substring($RepoRoot.Length).TrimStart('\', '/')) -replace '\\', '/'
            $released = Get-ReleasedBaseline -tag $lastTag -relativePath $relative
            if ($null -eq $released) {
                # No baseline at that tag = the package was not released there. That is a
                # BOOTSTRAP, not drift: there is no released surface that could have been
                # hidden, so there is nothing to refuse. Counting it as drift made the first
                # release after every `-Bootstrap` impossible, and a guard that refuses the
                # correct case is what teaches an operator to release by hand.
                $bootstrapPackages += $packageId
                continue
            }

            $current = (@(Get-Content -LiteralPath $baseline) | ForEach-Object { $_.TrimEnd() }) -join "`n"
            if ($current -ne $released) {
                # Print what is being overridden, not just that something was: the count of
                # moved baseline lines is what an operator acknowledges with -ForceBaselineDrift.
                $delta = @(Compare-Object -ReferenceObject ($released -split "`n") -DifferenceObject ($current -split "`n"))
                $addedLines = @($delta | Where-Object { $_.SideIndicator -eq '=>' }).Count
                $removedLines = @($delta | Where-Object { $_.SideIndicator -eq '<=' }).Count
                $refreshed += "$packageId (+$addedLines/-$removedLines lines since $lastTag)"
            }
        }
        if ($bootstrapPackages.Count -gt 0) {
            Write-Ok "$($bootstrapPackages -join ', '): no baseline at $lastTag - BOOTSTRAP, not drift"
            Write-Note "  a package that was not released at $lastTag has no released surface to compare"
            Write-Note "  against, so it is skipped here instead of being called drift."
        }
        if ($refreshed.Count -gt 0) {
            Write-Note "baselines already match this worktree, but not $lastTag ($($refreshed -join '; '))"
            Write-Note "  they were refreshed before this run, so 'API changed : false' understates the delta since"
            Write-Note "  $lastTag and the packages would ship with a y bump where an x bump is due."
            Write-Note "  Restore them first: git checkout $lastTag -- $BaselineDir"
            if ($ForceBaselineDrift) {
                Write-Note "  -ForceBaselineDrift: the delta above is acknowledged - releasing over it anyway."
            }
            else {
                Write-Note "  or pass -ForceBaselineDrift to acknowledge the delta and release anyway."
                if (-not $DryRun) {
                    Fail "baselines are ahead of $lastTag; restore them before releasing (see the notes above)"
                }
            }
        }
    }

    # -- the wire half of the version decision -------------------------------
    # Measured BEFORE the version is decided (fix round 1): the hash used to be
    # computed after `next-version` had already answered, which made it impossible to
    # move a check in front of the bump - and a number printed after the decision it
    # is supposed to inform is exactly the wrong order. The API diff above answers
    # "did the C# surface move"; it cannot answer "did the BYTES a peer reads move",
    # and a y bump is precisely the promise that nothing a consumer can observe
    # changed. The snapshot carries that answer. This still only WARNS (see below):
    # moving it earlier changes when it is known, not whether it can veto.
    $wireHash = Get-WireHash $RepoRoot
    $wireChange = "not pinned"
    if ($wireHash -and $lastTag) {
        $wireChange = Test-WireSnapshotChangedSince $lastTag
    }

    $decisionProjects = if ($lastTag) { Get-PackableProjects $RepoRoot } else { @() }

    # Get-PackableProjects is a measurement: it returns data and says nothing. The note about
    # multi-targeting belongs here, at the one place that decided to show anything, or it repeats
    # once per call (that function runs four times a release) and drowns the warnings it exists to
    # surface - a warning nobody can see is a warning that is not there.
    foreach ($project in $decisionProjects) {
        $tfmCount = @(@("$($project.TargetFramework)" -split ";") | Where-Object { $_ }).Count
        if ($tfmCount -gt 1) {
            Write-Note "$($project.PackageId) multi-targets ($($project.TargetFramework)): the TFM guard compares the SET, so this is measured"
        }
    }

    # Same question for the TFM set: "did the frameworks a consumer can restore against change".
    # next-version cannot see it and no api baseline carries it, so it is measured the way the wire
    # is - against what the last release SHIPPED (the .nupkg's lib/<tfm> folders).
    $tfmChange = "not compared"
    $tfmMoved = @()
    $tfmReasons = @()
    if ($lastTag) {
        # Test-TfmsChangedSince returns the ANSWER in State ("changed" / "unchanged") when it could
        # measure, and only "absent" / "unmeasurable" when it could not.
        $tfmResult = Test-TfmsChangedSince $lastTag $decisionProjects
        switch ("$($tfmResult.State)") {
            "changed" { $tfmChange = "changed"; $tfmMoved = @($tfmResult.Moved) }
            "unchanged" { $tfmChange = "unchanged" }
            "absent" { $tfmChange = "absent" }
            default { $tfmChange = "UNMEASURABLE"; $tfmReasons = @($tfmResult.Reasons) }
        }
    }

    # Get-PackableProjects is cheap (it parses csproj XML, no build), and the decision block is at
    # script scope where Invoke-Build's local $projects is not visible - so read it again here,
    # only when there is a last tag worth comparing against.
    $apiChanged = "false"
    if ($changed) { $apiChanged = "true" }
    $versionArgs = @("next-version", "--api-changed", $apiChanged, "--year", (Get-Date).Year)
    if ($lastTag) { $versionArgs += @("--last", $lastTag) }
    if ($ResetOnYearChange) { $versionArgs += "--reset-on-year-change" }
    if ($Bump) { $versionArgs += @("--bump", $Bump) }
    $nextVersion = @(Invoke-Tool $versionArgs)[-1].Trim()
    if ($script:ToolExit -ne 0) { Fail "next-version failed" }

    Write-Host ""
    Write-Step "Decision"
    if ($lastTag) { Write-Host "   last release : $lastTag" } else { Write-Host "   last release : (none)" }
    Write-Host "   API changed  : $apiChanged"
    if ($wireHash) {
        Write-Host "   wire hash    : $wireHash"
        if ($lastTag) { Write-Host "   wire changed : $wireChange (vs $lastTag)" }
        else { Write-Host "   wire changed : (no last tag to compare)" }
    }
    else {
        Write-Note "wire hash    : (no snapshot at $($script:WireSnapshotRelativePath)) - the wire is UNPINNED"
    }

    $tfmsNow = @($decisionProjects | ForEach-Object { "$($_.TargetFramework)" -split ";" } | Where-Object { $_ } | Sort-Object -Unique) -join ", "
    Write-Host "   tfms         : $tfmsNow"
    if (-not $lastTag) { Write-Host "   tfms changed : (no last tag to compare)" }
    elseif ($tfmChange -eq "UNMEASURABLE") {
        # The field only: the reasons belong with the other warnings, after `next version`, where
        # every note in this report lives. Printing them here split the block in two.
        Write-Host "   tfms changed : UNMEASURABLE" -ForegroundColor Yellow
    }
    elseif ($tfmChange -eq "absent") {
        Write-Host "   tfms changed : absent (no package of $lastTag on nuget.org)"
    }
    elseif ($tfmChange -eq "changed") {
        Write-Host "   tfms changed : changed (vs ${lastTag}): $($tfmMoved -join '; ')" -ForegroundColor Yellow
    }
    else { Write-Host "   tfms changed : $tfmChange (vs $lastTag)" }

    Write-Host "   next version : v$nextVersion" -ForegroundColor Green

    # WARN, never block. A release script that refuses to run is a release script people
    # work around; WireSnapshotTests in the release workflow's verify job is what
    # actually blocks a silent wire change. What this adds is the part a version number
    # cannot express - that the bytes moved - so it belongs in a commit message.
    if ($wireChange -eq "changed") {
        Write-Note "the wire shape MOVED since ${lastTag}: 'API changed : $apiChanged' does not cover it"
        Write-Note "  the commit that carried the new bytes must have a line starting with 'wire-change:'"
        Write-Note "  describing them, and any consumer pinned to the old shape (PicoAgent.Binding)"
        Write-Note "  must ship in lockstep. Announce it in the FEATURE commit: 'chore(release):' is a"
        Write-Note "  baseline refresh and cannot carry the description."
    }
    elseif ($wireChange -eq "absent") {
        Write-Note "the wire was not pinned at $lastTag (the snapshot post-dates it), so any shape change"
        Write-Note "  between $lastTag and here is UNMEASURABLE: check the commits since that tag for a"
        Write-Note "  'wire-change:' line - the JSON-RPC 2.0 conformance change is exactly such a commit,"
        Write-Note "  and 'API changed : $apiChanged' does not describe it. From the next release on, this"
        Write-Note "  comparison is exact."
    }

    # The TFM half, same posture as the wire half: WARN only. next-version has no framework input
    # and no api/*.public.txt carries one, so the version rule is blind to a dropped target - and a
    # consumer restoring it gets an incompatibility from dotnet, not a warning from us.
    if ($tfmChange -eq "changed") {
        Write-Note "the TARGET FRAMEWORKS MOVED since ${lastTag}:" -NoNewline
        Write-Note " $($tfmMoved -join '; ')"
        Write-Note "  that is an x-bump class change, and 'API changed : $apiChanged' cannot say it:"
        Write-Note "  api-surface reads assemblies and no baseline carries a framework. The commit that"
        Write-Note "  dropped or added one must carry a line starting with 'tfms-change:', in the same"
        Write-Note "  spirit as 'wire-change:'."
    }
    elseif ($tfmChange -eq "UNMEASURABLE") {
        Write-Note "the target frameworks could not be compared against ${lastTag}:"
        foreach ($reason in $tfmReasons) { Write-Note "  $reason" }
        Write-Note "  treat a framework change as UNANNOUNCED and check the csproj diff by hand."
    }

    $branchName = @((Invoke-GitRaw @("rev-parse", "--abbrev-ref", "HEAD")).Output)[0].Trim()
    $onReleaseBranch = $branchName -eq $script:ReleaseBranch

    if ($DryRun) {
        if (-not $onReleaseBranch) {
            Write-Note "HEAD is on '$branchName', not '$($script:ReleaseBranch)': a real run would refuse (pass -AllowBranch to override)"
        }
        Write-Host ""
        Write-Ok "Dry run - nothing written, no tag created."
        exit 0
    }

    Write-Step "Branch guard"
    if (-not $onReleaseBranch -and -not $AllowBranch) {
        Fail "releases are cut from '$($script:ReleaseBranch)', but HEAD is on '$branchName'. Merge into $($script:ReleaseBranch) and release there, or pass -AllowBranch to release this branch deliberately. (A tag publishes whatever commit it points at.)"
    }
    if ($onReleaseBranch) {
        Write-Ok "on $($script:ReleaseBranch)"
    }
    else {
        Write-Note "overriding the branch guard (-AllowBranch): tagging '$branchName'"
    }

    Write-Step "Refreshing baselines and tagging"
    foreach ($packageId in $currentSurfaces.Keys) {
        Copy-Item -LiteralPath $currentSurfaces[$packageId] -Destination (Join-Path $baselineRoot "$packageId.public.txt") -Force
    }
    foreach ($file in Get-ChildItem -Path $baselineRoot -Filter *.public.txt -File) {
        # BaseName strips only the last extension (PicoTui.public), so strip the
        # full .public.txt suffix explicitly.
        $baselinePackage = $file.Name.Substring(0, $file.Name.Length - ".public.txt".Length)
        if (-not $currentSurfaces.ContainsKey($baselinePackage)) {
            Write-Note "removing stale baseline for dropped package $baselinePackage"
            Remove-Item -LiteralPath $file.FullName -Force
        }
    }

    $null = Invoke-Git @("add", "--", $BaselineDir)
    # An unchanged API (y bump) refreshes the baselines to identical content:
    # only commit when something is actually staged, otherwise the no-op commit
    # fails and the tag is never created.
    $staged = Invoke-GitRaw @("diff", "--cached", "--quiet")
    if ($staged.ExitCode -ne 0) {
        $null = Invoke-Git @("commit", "-m", "chore(release): v$nextVersion")
        Write-Ok "committed baseline refresh"
    }
    else {
        Write-Note "baselines unchanged - tagging the current commit"
    }

    $null = Invoke-Git @("tag", "-a", "v$nextVersion", "-m", "v$nextVersion")
    Write-Ok "created tag v$nextVersion"

    if ($Push) {
        $null = Invoke-Git @("push", "origin", $branchName)
        $null = Invoke-Git @("push", "origin", "v$nextVersion")
        Write-Ok "pushed $branchName and v$nextVersion - the release workflow will publish"
    }
    else {
        Write-Host ""
        Write-Host "   Next: git push origin <branch> && git push origin v$nextVersion"
        Write-Host "   The release workflow publishes every package at v$nextVersion."
    }
}
finally {
    Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue
}
