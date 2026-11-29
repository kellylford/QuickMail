<#
.SYNOPSIS
    Opens the microsoft/winget-pkgs pull request for one QuickMail version, from the
    manifests scripts/winget-manifest.ps1 wrote. Called by .github/workflows/winget-submit.yml.

.DESCRIPTION
    Needs GH_TOKEN set to a classic personal access token with the public_repo scope.

    Everything goes through the GitHub API: nothing is cloned.

    The commit is built on the FORK's own master, not upstream's, so the new branch adds only
    the three manifest files to what the fork already has. Any change under .github/workflows
    that a branch brings into the fork needs the `workflow` scope, which this token
    deliberately lacks, and winget-pkgs changes its workflows about monthly. Building on
    upstream's master did exactly that whenever upstream had moved on: 0.8.77's branch
    creation was refused with a misleading 404 ("needs the repo scope") because upstream had
    changed spellCheck.yaml since the fork was last synced (#1140).

    The pull request still shows only the manifests. GitHub diffs a pull request from the
    merge base of the two branches, and the script checks that the fork's master is an
    ancestor of upstream's master, so that merge base is the fork's master itself and the
    only commit after it is ours.

.PARAMETER NoPullRequest
    Stop after pushing the branch. For testing the API steps.

.EXAMPLE
    pwsh scripts/winget-submit.ps1 -Version 0.8.72 -ManifestDir out/0.8.72
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $ManifestDir,
    [switch] $NoPullRequest
)

$ErrorActionPreference = 'Stop'
# Also what makes $branch safe to put inside the jq filter below.
if ($Version -notmatch '^\d+\.\d+\.\d+(-test)?$') { throw "Version '$Version' is not X.Y.Z." }
$upstream = 'microsoft/winget-pkgs'
$pkgDir = "manifests/k/KellyLford/QuickMail/$Version"
$branch = "KellyLford.QuickMail-$Version"

function Invoke-Gh {
    $out = & gh @args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "gh $($args -join ' ') failed: $out" }
    return $out
}

# True if the API path exists, false on 404, and an error for anything else, so a rate
# limit or an outage is never mistaken for "not there".
function Test-GhPath([string] $Path) {
    $out = & gh api $Path --silent 2>&1
    if ($LASTEXITCODE -eq 0) { return $true }
    if ("$out" -match 'HTTP 404') { return $false }
    throw "gh api $Path failed: $out"
}

# POST/PATCH a JSON body; returns the response's field.
function Send-GhJson([string] $Method, [string] $Path, $Body, [string] $Field) {
    $file = New-TemporaryFile
    try {
        [IO.File]::WriteAllText($file, ($Body | ConvertTo-Json -Depth 5 -Compress), [Text.UTF8Encoding]::new($false))
        # @() around the whole if: a one-element array would otherwise unroll to a string,
        # and splatting a string passes it one character at a time.
        [string[]] $jq = @(if ($Field) { '--jq', ".$Field" } else { '--silent' })
        return Invoke-Gh api -X $Method $Path --input $file @jq
    } finally { Remove-Item $file -ErrorAction SilentlyContinue }
}

$files = @(Get-ChildItem -LiteralPath $ManifestDir -Filter '*.yaml')
if ($files.Count -ne 3) { throw "Expected 3 manifests in $ManifestDir, found $($files.Count)." }

$login = Invoke-Gh api user --jq .login
$fork = "$login/winget-pkgs"

# An open pull request from this branch means a run for this version already got that far,
# and the branch may since carry fixes a moderator asked for. Never push over it. An exact
# check on the head branch, unlike the workflow's title search, which lags behind pull
# requests opened minutes ago.
# --head alone is a prefix search (0.8.7 finds 0.8.71's), so compare the name exactly.
$existing = Invoke-Gh pr list -R $upstream --author $login --head $branch --state open --json 'url,headRefName' `
    --jq "[.[] | select(.headRefName == `"$branch`")][0].url // empty"
if ($existing) {
    Write-Host "::notice::A pull request is already open for ${branch}: $existing"
    return
}

if (-not (Test-GhPath "repos/$fork")) {
    Invoke-Gh repo fork $upstream --clone=false --default-branch-only | Out-Null
    foreach ($i in 1..30) { if (Test-GhPath "repos/$fork") { break }; Start-Sleep -Seconds 5 }
}

# Try to bring the fork's master up to upstream's, only so the pull request starts from a
# recent base. Nothing depends on it: GitHub refuses the sync whenever upstream has changed a
# workflow since the last one (this token has no `workflow` scope), and the commit below is
# built on whatever the fork's master is afterwards.
$sync = & gh api -X POST "repos/$fork/merge-upstream" -f branch=master --jq .message 2>&1
if ($LASTEXITCODE -eq 0) { Write-Host "Fork sync: $sync" }
else { Write-Host "Fork not synced with ${upstream} (fine; building on the fork's own master): $sync" }

# Build on the fork's own master: its head commit and that commit's tree. Both are objects the
# fork already has, which also rules out "base_tree is not a valid tree oid" (HTTP 422), the
# failure of 0.8.75's first submission, when the tree was based on an upstream commit the fork
# had not received yet.
$upstreamHead = Invoke-Gh api "repos/$upstream/git/ref/heads/master" --jq .object.sha
$base = Invoke-Gh api "repos/$fork/git/ref/heads/master" --jq .object.sha
$baseTree = Invoke-Gh api "repos/$fork/git/commits/$base" --jq .tree.sha

# The pull request shows every commit after the merge base. If the fork's master had commits
# of its own (not in upstream), they would ride along, so refuse rather than submit them.
# "behind" or "identical" means the fork's master is an ancestor of upstream's. Compared across
# the fork network by branch name: a bare SHA from the fork 404s on upstream once the fork has a
# commit of its own, which is exactly the case this is here to catch.
$resetHint = "Reset the fork's master to upstream's by hand."
$relation = & gh api "repos/$upstream/compare/master...${login}:master?per_page=1" --jq .status 2>&1
if ($LASTEXITCODE -ne 0) {
    throw "Could not compare $fork master with $upstream master ($relation). If the fork's master has commits of its own, the pull request would carry them. $resetHint"
}
if ($relation -notin 'behind', 'identical') {
    throw "$fork master ($base) is '$relation' relative to $upstream master ($upstreamHead), not behind or identical: it has commits upstream lacks, which the pull request would carry. $resetHint"
}
Write-Host "Base: $fork master $base ($relation relative to $upstream master $upstreamHead)"

# One commit holding the three files, on top of the fork's master.
$entries = foreach ($f in $files) {
    @{ path = "$pkgDir/$($f.Name)"; mode = '100644'; type = 'blob'
       content = [IO.File]::ReadAllText($f.FullName) }
}
$tree = Send-GhJson POST "repos/$fork/git/trees" @{ base_tree = $baseTree; tree = @($entries) } 'sha'
$commit = Send-GhJson POST "repos/$fork/git/commits" @{
    message = "New version: KellyLford.QuickMail version $Version"; tree = $tree; parents = @($base) } 'sha'

# The branch is new, or left over from a run that failed before opening its pull request
# (checked above), so replacing it is safe. Deleted and created afresh rather than force-moved:
# a new ref is checked against the fork's history alone, whereas how GitHub's workflow-scope
# check treats a forced move from an older tip (possibly built on upstream's master, as before
# #1140) is not documented.
if (Test-GhPath "repos/$fork/git/ref/heads/$branch") {
    Invoke-Gh api -X DELETE "repos/$fork/git/refs/heads/$branch" --silent | Out-Null
    Write-Host "Deleted ${fork}:$branch, left over from an earlier run with no open pull request."
}
Send-GhJson POST "repos/$fork/git/refs" @{ ref = "refs/heads/$branch"; sha = $commit } | Out-Null
Write-Host "Pushed $commit to ${fork}:$branch"

if ($NoPullRequest) { return }

$body = @"
## 📖 Description

Update KellyLford.QuickMail to $Version. Submitted by QuickMail's release workflow from the same template as every earlier version, changing only the version, the release date, the two MSI URLs and their SHA256 hashes, and ReleaseNotesUrl.

## ✅ Checklist

- [x] Signed the [Contributor License Agreement](https://cla.opensource.microsoft.com)
- [ ] Linked to an issue (if applicable)

## 📦 Manifest Checklist

- [x] Checked that there aren't other open [pull requests](https://github.com/microsoft/winget-pkgs/pulls) for the same manifest update/change
- [x] This PR only modifies one (1) manifest
- [ ] Validated manifest locally with ``winget validate --manifest <path>``: the workflow runs on Linux; the template it fills passes ``winget validate``.
- [ ] Tested manifest locally with ``winget install --manifest <path>``: not for this version.
- [x] Manifest conforms to the [1.28 schema](https://github.com/microsoft/winget-pkgs/tree/master/doc/manifest/schema/1.28.0)
"@
$bodyFile = New-TemporaryFile
[IO.File]::WriteAllText($bodyFile, $body, [Text.UTF8Encoding]::new($false))
$url = Invoke-Gh pr create -R $upstream --base master --head "${login}:$branch" `
    --title "Update: KellyLford.QuickMail to $Version" --body-file $bodyFile
Write-Host "::notice::Opened $url"
if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value "winget pull request: $url" }
