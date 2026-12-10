---
paths:
  - "docs/**"
  - "scripts/build-release-history.py"
  - "scripts/setup-gh-pages.ps1"
  - ".github/workflows/publish-user-guide.yml"
  - ".github/workflows/quickmail.yml"
  - "QuickMail/ViewModels/MainViewModel*.cs"
---

## User Guide Publishing

The user guide (`docs/USER-GUIDE.md`) is automatically converted to HTML and published to GitHub Pages via `.github/workflows/publish-user-guide.yml`.

### Publishing the User Guide

**Manual publish** — any time, independent of release:
1. Go to **Actions** → **Publish User Guide** → **Run workflow** (green button), **on `main`**
2. Workflow generates single-page (`full.html`) and sectioned HTML with navigation (`index.html`)
3. Deployed to `https://kellylford.github.io/QuickMail/`

The deploy goes through the `github-pages` environment, which admits only `main` and `v*`
tags, so a run started on any other branch is refused rather than publishing that branch.

**Automatic publish** — the `publish-guide` job at the end of `quickmail.yml` calls this
workflow after the release job, on every `v*` tag.

There is no `release: published` trigger any more. It never fired for our releases
(`softprops/action-gh-release` creates them with `GITHUB_TOKEN`, and GitHub does not start
workflow runs from events a `GITHUB_TOKEN` raised — 0.8.44 shipped with the site still
saying 0.8.43 because of it), and for a release made by hand it let anyone with write access
republish an old tag's docs. The publish job runs only on `main` or in a `v*` tag push's
release run; after a release made by hand, run the workflow on `main`.

The version shown on the page comes from the **v\* tags**, not from anything in
`USER-GUIDE.md` — the guide contains no version string. It is the tag on the commit being
published, and failing that the newest tag in the checkout, so a run by hand mid-cycle
names the version people can actually download. It used to read `<Version>` from
`QuickMail.csproj`, which is the version being *worked on*: identical on a tag, but a
mid-cycle run then published a guide announcing a version that did not exist yet. A site
showing a stale version means the workflow has not run since the last release, never that
a document needs editing. The publish must still run from the tagged commit so the content
matches the release; `needs: build` in the same run guarantees that, and the checkout uses
`fetch-depth: 0` because the tags are now load-bearing.

**Every released version needs `docs/release-notes-vX.Y.Z.md`.** `scripts/build-release-history.py`
generates one page per release from those files, plus `releases.html` listing them all, and
the User Guide's Release History section points at it. The script is driven by the tags: a
notes file with no tag is an unreleased version and stays out of the history, and a tag with
no notes file **fails the run** rather than quietly dropping that release from the record.
It strips the Reporting Issues and Download footers, but only where they are a trailing
block — an older file that opens with a download table keeps it, since prose was written
inside those sections up to 0.8.34. Run it with `--dry-run` to check what it would generate
without needing pandoc.

**Before you ship a release**: Update `docs/USER-GUIDE.md` with any changes. The tag
publishes it; a manual run is only for guide edits between releases.

**The Pages site is more than the user guide.** Every deploy (GitHub's `actions/deploy-pages`, formerly `peaceiris/actions-gh-pages` onto a `gh-pages` branch) replaces the whole site, so anything that is not written into `build/docs/` during the workflow is deleted on deploy — there is no branch to add a file to by hand, and the old `gh-pages` branch is no longer served. That is why `docs/privacy.html` 404'd for months while sitting in the repository (issue #556). Every standalone page is therefore either generated (the articles step) or copied (`docs/privacy.html`) inside the workflow. The privacy URL, `https://kellylford.github.io/QuickMail/privacy.html`, is cited by Google OAuth verification and by the winget manifest's `PrivacyUrl`; the copy step fails the run rather than deploying without it.

**Keep `docs/privacy.html` current with the code.** It enumerates the OAuth scopes QuickMail requests, every network destination it contacts, and what a bug report carries. Adding a scope (`Services/OAuthService.cs`, `Services/GoogleOAuthService.cs`), a new outbound host, or a new field in a bug report means updating that page in the same change, and giving it a new effective date.

**Release notes structure**: Every `docs/release-notes-vX.Y.Z.md` runs in this order — what is new (the Changed/Fixed sections), then the **Reporting Issues** footer, then the **Download** footer last. What shipped is what people came to read; the download table is reference material and does not go first. The canonical text of both footers lives in `docs/reporting-issues-footer.md` and `docs/download-footer.md` — copy the section below each one's divider. Keep Reporting Issues in sync with the User Guide's page (`reporting-issues.html`), and replace every `X.Y.Z` in the Download footer with the version being released.

The Download footer's asset links are **live URLs written before the release exists**: `https://github.com/kellylford/QuickMail/releases/download/v<TAG>/<ASSET>` is predictable, and the four asset names are exactly what `quickmail.yml` uploads, so they resolve the moment the tag's release is published. If you rename a release asset in that workflow, fix `docs/download-footer.md` in the same change or every future release ships four dead links.

### GitHub Pages Setup (One-time)

Run the setup script once:
```bat
.\scripts\setup-gh-pages.ps1
```

This sets GitHub Pages to serve what `publish-user-guide.yml` deploys (build type "GitHub Actions"), not a branch. Serving a branch would let anyone with write access publish the site by pushing to it. The published guide appears at `https://kellylford.github.io/QuickMail/`.

### Help Menu Link

Users access the guide via **Help** → **Open User Guide** (F1). The link in `MainViewModel.ViewUserGuide()` points to `https://kellylford.github.io/QuickMail/`.
