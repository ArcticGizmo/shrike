---
name: release-next-version
description: Ship the current branch as the next Shrike release. Builds and tests locally, opens (or reuses) a PR for the current branch, waits for any PR checks, stops and reports a FAIL if the local gate or any check fails, otherwise squash-merges it, then tags the new main head with the csproj version (vX.Y.Z) and pushes the tag, which kicks off the Release workflow — and watches that workflow until the GitHub Release is published or the build fails. Use when the user says "release next version", "release this", "/release-next-version", or wants to merge the current branch and cut the tagged release.
---

# Release Next Version

Takes the current branch from "done" to "published release": local build + tests → PR → squash-merge →
tag the new `main` head → push the tag → watch the Release workflow to completion. Pushing a `v*` tag
triggers `.github/workflows/release.yml`, which builds, packs with Velopack and publishes the GitHub Release.

Invoking this skill is the user's go-ahead for the outward-facing steps (pushing the branch, opening the
PR, merging, pushing the tag). Anything *not* listed here (force-pushes, bypassing checks, deleting
branches, re-tagging) is out of scope — stop and ask.

## Repo facts this relies on

- Repo is `ArcticGizmo/shrike`; **squash-merge only** (merge commits and rebase are disabled). The remote
  branch is **not** auto-deleted on merge — leave it; deleting it is the user's call.
- Tags are **lightweight**, `vMAJOR.MINOR.PATCH`, and must match `<Version>` in
  `src/Shrike.App/Shrike.App.csproj` (the release build takes its version from the tag).
- There is **no PR CI workflow** — `release.yml` is the only workflow, so a PR normally reports **no
  checks**. The local build + test run in step 2 is the gate. If checks do appear (someone added CI),
  they must pass too.
- The Release workflow (`release.yml`) is a single Windows job, `release`: publish → fetch bundled ffmpeg
  → `vpk pack` → generate and verify `SHA256SUMS.txt` → create the GitHub Release. It creates the Release
  only as its last step, so a failed run means no Release is published. A tag-triggered run's
  `headBranch` is the tag name (e.g. `v0.3.11`). No `timeout-minutes` is set; a healthy run takes
  roughly 5–15 minutes.
- Work often happens in a git worktree, where `main` may be checked out elsewhere — so this skill never
  checks out or pulls `main`; it tags `origin/main` after fetching.
- Use the Bash tool (Git Bash) for the snippets below.

## Steps

### 1. Preflight — gather everything in one batch

```bash
BRANCH=$(git rev-parse --abbrev-ref HEAD); echo "BRANCH=$BRANCH"
echo "=== status ==="; git status --porcelain
git fetch origin --tags --quiet
VERSION=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' src/Shrike.App/Shrike.App.csproj | head -1); echo "VERSION=$VERSION"
echo "LAST_TAG=$(git tag --sort=-v:refname | head -1)"
echo "TAG_EXISTS_LOCAL=$(git tag -l "v$VERSION")"
echo "TAG_EXISTS_REMOTE=$(git ls-remote --tags origin "refs/tags/v$VERSION")"
echo "=== commits on $BRANCH not on origin/main ==="
git log origin/main..HEAD --no-merges --pretty=format:'%h %s'
echo; echo "=== existing PR ==="; gh pr view --json number,state,url,title 2>&1
```

Stop and report (don't try to fix it yourself) if any of these hold:

- `BRANCH` is `main` (or detached `HEAD`) — there's nothing to PR. Say so.
- The working tree is dirty — uncommitted changes wouldn't be in the release. List them and ask
  whether to commit them first.
- There are no commits on the branch ahead of `origin/main`.
- `v$VERSION` already exists (locally or on the remote), or `VERSION` isn't greater than `LAST_TAG` —
  the version hasn't been bumped. Suggest running `/bump-version` (and committing its csproj +
  `CHANGELOG.md` edits) first. Never move or overwrite an existing tag.
- An existing PR for the branch is `CLOSED` or `MERGED` — ask rather than open a second one.

### 2. Local gate — build and test

With no PR CI, this is what stands between the branch and a release. Stop any running Shrike first so
the build can't trip over a locked binary (see `CLAUDE.md`):

```bash
powershell -NoProfile -Command "Get-Process shrike -ErrorAction SilentlyContinue | Stop-Process -Force"
dotnet build shrike.slnx -c Release 2>&1 | tail -5
echo "BUILD=EXIT_${PIPESTATUS[0]}"
dotnet test shrike.slnx -c Release --no-build 2>&1 | tail -15
echo "TEST=EXIT_${PIPESTATUS[0]}"
```

If either exit is non-zero, **stop: this is a FAIL that needs fixing.** Report back headed
**`RELEASE FAILED — local build/tests did not pass`**, with the compiler errors or failing test names.
Nothing has been pushed at this point. Don't attempt a fix unless the user asks.

### 3. Push the branch and open (or reuse) the PR

```bash
git push -u origin HEAD
```

If step 1 found an `OPEN` PR, reuse it. Otherwise create one against `main`:

- **Title:** a concise summary of the branch's net change (if the branch is a single feature, its name;
  otherwise the headline items), ending with `; bump to v$VERSION` when the branch carries the bump —
  matching history, e.g. `Keep recording countdown out of the capture; bump to v0.3.10`.
- **Body:** a short `## Summary` of the user-facing changes (from the commit list in step 1 and, if
  present, the new `## [v$VERSION]` section in `CHANGELOG.md`), a `## Test plan` noting the local
  build + test result from step 2 and anything still unverified live, then the PR attribution line.

Write the body to a temp file and pass it with `--body-file` (avoids quoting trouble):

```bash
gh pr create --base main --head "$BRANCH" --title "<title>" --body-file <file>
```

Record the PR number and URL.

### 4. Check for PR checks

Shrike has no PR CI today, so expect none — but if a workflow has been added since, it must pass. Give
checks a short window to register:

```bash
PR=<number>
found=0
for i in $(seq 1 6); do
  if gh pr checks "$PR" 2>&1 | grep -q 'no checks reported'; then sleep 10; else found=1; break; fi
done
if [ "$found" = 0 ]; then echo "RESULT=NO_CHECKS"; exit 0; fi
gh pr checks "$PR" --watch --fail-fast --interval 30
echo "RESULT=EXIT_$?"
```

If checks were found, run the watch with the Bash tool's `run_in_background: true` and a timeout of about
45 minutes (`2700000` ms), then wait for the completion notification — don't poll.

- **`NO_CHECKS`** — expected (no PR CI). The local gate in step 2 stands in; continue to step 5.
- **`EXIT_0`** — all checks passed. Continue to step 5.
- **Any other exit** — a check failed (or was cancelled). **Stop: this is a FAIL that needs fixing.**
  Do not merge, do not tag. Gather the evidence:

  ```bash
  gh pr checks "$PR"
  gh run list --branch "$BRANCH" --limit 1 --json databaseId,url,conclusion,workflowName
  gh run view <databaseId> --log-failed | tail -80
  ```

  Report back headed **`RELEASE FAILED — checks did not pass`**, with the PR URL, which job/step failed,
  the run URL, and the relevant tail of the failed log. Leave the PR open. Don't attempt a fix unless the
  user asks.

### 5. Squash-merge

```bash
gh pr merge "$PR" --squash
```

Don't pass `--delete-branch` (leave both the local and remote branch alone — deleting them is the
user's call). Don't pass `--admin` or `--auto`. If the merge is refused (required review, branch
protection, merge conflict), stop and report the message.

Then confirm the merge and capture the squash commit — from `origin/main`, without touching any local
branch (`main` may be checked out in another worktree):

```bash
gh pr view "$PR" --json state,mergeCommit -q '.state + " " + .mergeCommit.oid'
git fetch origin --tags --quiet
echo "MAIN_HEAD=$(git rev-parse origin/main)"
```

`state` must be `MERGED`. Normally `MAIN_HEAD` equals the merge commit. If it doesn't, something else
landed on `main` in the meantime — stop and ask which commit to tag rather than guessing.

### 6. Tag the new main head and push the tag

```bash
git tag "v$VERSION" "$MAIN_HEAD"
git push origin "v$VERSION"
```

(Lightweight tag, matching the existing ones.) Then find the Release run the tag triggered, filtering on
the tag so a stale or concurrent run can't be picked up. It can take a few seconds to register:

```bash
RUN=""
for i in $(seq 1 24); do
  RUN=$(gh run list --workflow release.yml --branch "v$VERSION" --event push --limit 1 --json databaseId -q '.[0].databaseId')
  [ -n "$RUN" ] && break
  sleep 5
done
echo "RUN=$RUN"
[ -n "$RUN" ] && gh run view "$RUN" --json url -q .url
```

If `RUN` is still empty after ~2 minutes, stop and report: the tag is pushed but no Release run started
(check the Actions tab — the workflow may be disabled). Don't re-push or re-tag.

### 7. Watch the Release workflow

A healthy run takes 5–15 minutes, so run the watch with the Bash tool's `run_in_background: true` and a
timeout of 60 minutes (`3600000` ms), then wait for the completion notification — don't poll. The watch
output is redirected because `gh run watch` redraws the whole job table every interval; the summary after
it is what you read:

```bash
RUN=<id>
gh run watch "$RUN" --exit-status --interval 30 > /dev/null 2>&1
echo "RESULT=EXIT_$?"
gh run view "$RUN" --json status,conclusion,url,jobs \
  -q '"run: " + .status + " " + (.conclusion // "-") + "  " + .url, (.jobs[] | "  " + .name + ": " + .status + " " + (.conclusion // "-"))'
```

Then branch on the result:

- **`EXIT_0`** — the run succeeded. Confirm the Release really exists with the assets the install path
  depends on:

  ```bash
  gh release view "v$VERSION" --json url,isDraft,assets \
    -q '.url, ("draft: " + (.isDraft|tostring)), (.assets[] | "  " + .name)'
  ```

  `Shrike-win-Setup.exe` and `SHA256SUMS.txt` must both be listed (`install.ps1` resolves the first and
  verifies it against the second), alongside the Velopack feed files the in-app updater reads. If either
  is missing, or the Release is a draft, report it as a problem — the run went green but the installer
  can't use this release.
- **Any other exit** — the job failed or was cancelled. **Stop: this is a RELEASE BUILD FAILURE.** The tag
  is pushed but, because the Release is only created as the last step, **no GitHub Release was
  published**. Gather the evidence:

  ```bash
  gh run view "$RUN" --log-failed | tail -80
  ```

  Report back headed **`RELEASE BUILD FAILED — v$VERSION tagged, no Release published`**, with the run URL,
  which step failed, and the relevant tail of the failed log. Don't re-run, re-tag, delete the tag or
  push a fix on your own — say that the usual recovery once the cause is understood is
  `gh run rerun "$RUN" --failed` (a flaky runner or download) or a fix plus a new patch version (a real
  break), and let the user choose.
- **The background task timed out** (no `RESULT` line after 60 minutes) — the run is still going or stuck.
  Report the run URL and the current job status (the `gh run view` line above), and don't wait further
  unless asked.

### 8. Report back

Print, plainly:

- **`Released v$VERSION`**
- The PR URL (merged) and the squash commit SHA that was tagged.
- The Release workflow run URL and its outcome.
- The GitHub Release URL and confirmation that `Shrike-win-Setup.exe` and `SHA256SUMS.txt` are attached.
- That the branch `$BRANCH` still exists locally and on the remote, and that local `main` was not
  touched (`git pull` it when convenient).

On any stop in steps 1–7, report exactly which step stopped, why, and what state things were left in
(e.g. "PR #12 open, not merged, no tag", or "PR #12 merged, v0.3.11 tagged, Release build failed at
Pack with Velopack — no Release published").
