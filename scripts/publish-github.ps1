param(
    [string]$Owner = 'icodeintx',
    [string]$Repository = 'StarTours'
)
$ErrorActionPreference = 'Stop'
if ($Owner -notmatch '^[A-Za-z0-9-]+$' -or $Repository -notmatch '^[A-Za-z0-9_.-]+$') { throw 'Invalid GitHub repository name.' }
$projectRoot = Split-Path -Parent $PSScriptRoot
$repoPath = "$Owner/$Repository"
$remoteUrl = "https://github.com/$repoPath.git"
Push-Location $projectRoot
try {
    $login = & gh api user --jq .login
    if ($LASTEXITCODE -ne 0) { throw 'Sign in first: gh auth login --hostname github.com --git-protocol https --web' }
    if ($login -ne $Owner) { throw "Sign in as $Owner before publishing. Active login: $login." }
    if (-not (Test-Path -LiteralPath '.git')) {
        & git init --initial-branch=main
        if ($LASTEXITCODE -ne 0) { throw 'Could not initialize the local Git repository.' }
    }
    $branch = & git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne 'main') { throw 'Run initial publication from the main branch.' }
    $origin = & git remote get-url origin 2>$null
    if ($LASTEXITCODE -eq 0 -and $origin -notin @($remoteUrl, "https://github.com/$repoPath", "git@github.com:$repoPath.git")) {
        throw "The existing origin points elsewhere: $origin. No remote was changed."
    }
    & git rev-parse --verify HEAD *> $null
    if ($LASTEXITCODE -ne 0) {
        & git add --all
        if ($LASTEXITCODE -ne 0) { throw 'Could not stage the initial application. Run this script from your own terminal with write access to .git.' }
        & git diff --cached --check
        if ($LASTEXITCODE -ne 0) { throw 'The staged files contain whitespace errors. Review them before publishing.' }
        & git commit -m 'Initial Star Tours application and repository policies'
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the initial commit. Check your Git name/email configuration.' }
    } else {
        $pending = & git status --porcelain
        if ($pending) { throw 'The repository already has commits and pending changes. Commit your intended changes before rerunning publication.' }
    }
    $metadata = & gh repo view $repoPath --json owner,isPrivate,defaultBranchRef 2>$null
    if ($LASTEXITCODE -ne 0) {
        & gh repo create $repoPath --private --description 'Star Tours: a multiplayer space trading and exploration game.'
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the private GitHub repository. No public repository was created.' }
    } else {
        $existing = ($metadata -join "`n") | ConvertFrom-Json
        if (-not $existing.isPrivate) { throw 'An existing public repository has this name. Publication stopped; visibility was not changed.' }
        if ($existing.defaultBranchRef -and -not $origin) { throw 'A nonempty repository already has this name. Publication stopped to avoid adopting an unrelated repository.' }
    }
    if (-not $origin) {
        & git remote add origin $remoteUrl
        if ($LASTEXITCODE -ne 0) { throw 'Could not add the GitHub origin remote.' }
    }
    # Use the existing authenticated CLI without changing global Git credentials.
    & git -c 'credential.https://github.com.helper=' -c 'credential.https://github.com.helper=!gh auth git-credential' push --set-upstream origin main
    if ($LASTEXITCODE -ne 0) { throw 'Initial push failed. No force push was attempted.' }
    & (Join-Path $PSScriptRoot 'configure-github.ps1') -Owner $Owner -Repository $Repository
    & git switch -c feature/development
    if ($LASTEXITCODE -ne 0) { throw 'GitHub was configured, but the local development branch could not be created.' }
    Write-Host "Published https://github.com/$repoPath and switched to feature/development."
} finally { Pop-Location }
