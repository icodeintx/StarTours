param(
    [string]$Owner = 'icodeintx',
    [string]$Repository = 'StarTours'
)
$ErrorActionPreference = 'Stop'
if ($Owner -notmatch '^[A-Za-z0-9-]+$' -or $Repository -notmatch '^[A-Za-z0-9_.-]+$') { throw 'Invalid GitHub repository name.' }
$repoPath = "$Owner/$Repository"
$projectRoot = Split-Path -Parent $PSScriptRoot
$requestDirectory = Join-Path $projectRoot '.local'
New-Item -ItemType Directory -Path $requestDirectory -Force | Out-Null
function Invoke-GitHubApi([string]$Method, [string]$Endpoint, $Body = $null) {
    $requestPath = $null
    try {
        $arguments = @('api', '--method', $Method, $Endpoint, '-H', 'Accept: application/vnd.github+json', '-H', 'X-GitHub-Api-Version: 2026-03-10')
        if ($null -ne $Body) {
            $requestPath = Join-Path $requestDirectory ("github-request-" + [guid]::NewGuid().ToString('N') + '.json')
            [IO.File]::WriteAllText($requestPath, ($Body | ConvertTo-Json -Depth 20), [Text.UTF8Encoding]::new($false))
            $arguments += @('--input', $requestPath)
        }
        $response = & gh @arguments
        if ($LASTEXITCODE -ne 0) { throw "GitHub request failed: $Method $Endpoint. Check authentication, repository administration access, and private-repository ruleset availability on your plan." }
        if ($response) { ($response -join "`n") | ConvertFrom-Json }
    } finally { if ($requestPath) { Remove-Item -LiteralPath $requestPath -Force } }
}
$user = Invoke-GitHubApi 'GET' 'user'
if ($user.login -ne $Owner) { throw "Sign in as $Owner before configuring this personal repository. Active login: $($user.login)." }
$repo = Invoke-GitHubApi 'GET' "repos/$repoPath"
if ($repo.owner.type -ne 'User' -or $repo.owner.login -ne $Owner -or -not $repo.permissions.admin) {
    throw 'This configuration requires your personal repository and administrative access.'
}
Invoke-GitHubApi 'PATCH' "repos/$repoPath" @{
    default_branch = 'main'; allow_squash_merge = $true; allow_merge_commit = $false
    allow_rebase_merge = $false; delete_branch_on_merge = $true
} | Out-Null
$target = @{ ref_name = @{ include = @('refs/heads/main'); exclude = @() } }
# Nobody bypasses PRs, CI, branch naming, deletion protection, or force-push protection.
$integrity = @{
    name = 'Main - feature PRs and checks'; target = 'branch'; enforcement = 'active'
    bypass_actors = @(); conditions = $target
    rules = @(
        @{ type = 'deletion' }, @{ type = 'non_fast_forward' },
        @{ type = 'pull_request'; parameters = @{
            required_approving_review_count = 0; dismiss_stale_reviews_on_push = $false
            require_code_owner_review = $false; require_last_push_approval = $false
            required_review_thread_resolution = $true; allowed_merge_methods = @('squash')
        } },
        @{ type = 'required_status_checks'; parameters = @{
            strict_required_status_checks_policy = $true; do_not_enforce_on_create = $false
            required_status_checks = @(@{ context = 'verify' }, @{ context = 'Feature branch policy' })
        } }
    )
}
# The individual owner may bypass review only via a PR; integrity rules still apply.
$review = @{
    name = 'Main - owner approval'; target = 'branch'; enforcement = 'active'; conditions = $target
    bypass_actors = @(@{ actor_id = $user.id; actor_type = 'User'; bypass_mode = 'pull_request' })
    rules = @(@{ type = 'pull_request'; parameters = @{
        required_approving_review_count = 1; dismiss_stale_reviews_on_push = $true
        require_code_owner_review = $true; require_last_push_approval = $false
        required_review_thread_resolution = $true; allowed_merge_methods = @('squash')
    } })
}
$existing = @(Invoke-GitHubApi 'GET' "repos/$repoPath/rulesets?per_page=100")
foreach ($configuration in @($integrity, $review)) {
    $matching = @($existing | Where-Object name -EQ $configuration.name)
    if ($matching.Count -gt 1) { throw "Multiple rulesets named '$($configuration.name)' exist. Inspect them before applying changes." }
    if ($matching.Count -eq 1) {
        $saved = Invoke-GitHubApi 'PUT' "repos/$repoPath/rulesets/$($matching[0].id)" $configuration
    } else {
        $saved = Invoke-GitHubApi 'POST' "repos/$repoPath/rulesets" $configuration
    }
    $verified = Invoke-GitHubApi 'GET' "repos/$repoPath/rulesets/$($saved.id)"
    if ($verified.enforcement -ne 'active') { throw "Ruleset '$($configuration.name)' is not active." }
    if ($verified.target -ne 'branch' -or @($verified.conditions.ref_name.include).Count -ne 1 -or
        $verified.conditions.ref_name.include[0] -ne 'refs/heads/main' -or @($verified.conditions.ref_name.exclude).Count -ne 0) {
        throw "Ruleset '$($configuration.name)' does not target main exactly."
    }
    $actors = @($verified.bypass_actors)
    if ($configuration.name -eq $integrity.name) {
        if ($actors.Count -ne 0) { throw 'The main integrity rules unexpectedly allow bypass.' }
        foreach ($kind in @('deletion','non_fast_forward','required_status_checks')) {
            if (-not ($verified.rules | Where-Object type -EQ $kind)) { throw "The main integrity rule '$kind' is missing." }
        }
        $checks = $verified.rules | Where-Object type -EQ 'required_status_checks'
        if (-not $checks.parameters.strict_required_status_checks_policy -or
            (@($checks.parameters.required_status_checks.context | Sort-Object) -join ',') -ne 'Feature branch policy,verify') {
            throw 'The required build and feature-branch checks do not match.'
        }
    } elseif ($actors.Count -ne 1 -or $actors[0].actor_type -ne 'User' -or $actors[0].actor_id -ne $user.id -or
        $actors[0].bypass_mode -ne 'pull_request') { throw 'The review override does not belong exclusively to the owner for PRs.' }
    $expectedPr = $configuration.rules | Where-Object type -EQ 'pull_request'
    $actualPr = $verified.rules | Where-Object type -EQ 'pull_request'
    if (-not $actualPr) { throw 'The pull-request requirement is missing.' }
    foreach ($field in @('required_approving_review_count','require_code_owner_review','dismiss_stale_reviews_on_push','require_last_push_approval','required_review_thread_resolution')) {
        if ($actualPr.parameters.$field -ne $expectedPr.parameters[$field]) { throw "The pull-request setting '$field' does not match." }
    }
    Write-Host "Verified active ruleset: $($verified.name)"
}
Write-Host "Configured https://github.com/$repoPath with owner-only approval and a PR-only owner override."
