# GitHub workflow

The intended repository is private `icodeintx/StarTours`, with `main` as its default branch. The first application snapshot bootstraps the empty repository. Every later change goes through a `feature/<description>` branch and a pull request into `main`.

For first publication, run `gh auth login --hostname github.com --git-protocol https --web`, then `.\scripts\publish-github.ps1` from the project root. This creates the initial local commit, creates a private repository, pushes the bootstrap snapshot, applies and verifies the rules, and switches to `feature/development`. It does not force-push or change another remote, and stops rather than weakening protections if GitHub rejects them.

```powershell
git switch main
git pull --ff-only
git switch -c feature/describe-the-change
# Make and verify the change.
git add <files>
git commit -m "Describe the change"
git push -u origin feature/describe-the-change
gh pr create --base main --fill
```

## Review and owner override

`.github/CODEOWNERS` designates `@icodeintx` as the sole owner of every file, including the policy files. Required code-owner review means other users' approvals cannot substitute for the owner's approval. GitHub may still allow other people to submit advisory reviews.

Two active rulesets protect `main`:

- **Main - feature PRs and checks** requires a PR, the `verify` and `Feature branch policy` checks, up-to-date branches, resolved review conversations, and squash merging. Force pushes and deletion are blocked. This ruleset has no bypass actors.
- **Main - owner approval** requires one code-owner approval and dismisses stale approvals after new commits. Only the individual `icodeintx` user receives a pull-request-only bypass of this approval rule.

GitHub does not allow a PR author to approve their own PR. For your own PR, wait for the checks to pass and use GitHub's bypass/merge control as the configured owner. This is a review override, not a fabricated self-approval. It does not bypass the separate integrity ruleset or enable direct pushes to `main`.

Feature branch naming is checked by GitHub Actions. Keep the repository private; if GitHub reports that active rulesets require a plan upgrade for private repositories, upgrade the account or explicitly choose another approach. Do not silently make the application public or treat a disabled ruleset as protection.

## Apply or repair settings

The committed files describe policy but cannot enable GitHub protections themselves. After GitHub authentication and the initial push, run:

```powershell
gh auth login --hostname github.com --git-protocol https --web
.\scripts\configure-github.ps1
```

The script checks the authenticated personal owner, applies repository merge settings, creates or updates the two named rulesets, and reads them back to verify active enforcement. It preserves unrelated rulesets. Runtime saves, backups, credentials, dependencies, and generated frontend output are excluded from Git.
