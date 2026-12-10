---
paths:
  - ".github/**"
  - "relay/**"
  - "installer/**"
  - "scripts/write-credential-partials.ps1"
  - "scripts/winget-*.ps1"
  - "docs/release-notes-*.md"
  - "QuickMail/QuickMail.csproj"
---

## Secrets, environments and releasing

A collaborator with write access must not be able to read a secret, sign, release, deploy the
relay or publish the website from a branch of their own. Repository secrets cannot promise
that — any workflow pushed to any branch can read them — so **every secret belongs in a GitHub
environment**, and the environment's protection decides which runs get in. The table is the
intended layout. Where each secret actually is today is kept in the maintainer's private notes
(Claude's project memory); check there before touching any secret:

| Environment | Protection | Secrets | Entered by |
|---|---|---|---|
| `azure-signing` | Kelly's approval | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `BUG_REPORT_RELAY_KEY` | `quickmail.yml` `build` on `v*` tags only; `build-installer.yml` |
| `relay` | `main` only | `CLOUDFLARE_API_TOKEN`, `RELAY_GITHUB_APP_ID`, `RELAY_GITHUB_INSTALLATION_ID`, `RELAY_GITHUB_PRIVATE_KEY`, `BUG_REPORT_RELAY_KEY` | `deploy-relay.yml` `deploy` |
| `live-smoke` | `main` only | `LIVE_IMAP_HOST`, `LIVE_IMAP_PORT`, `LIVE_IMAP_SSL`, `LIVE_SMTP_HOST`, `LIVE_SMTP_PORT`, `LIVE_SMTP_SSL`, `LIVE_USER`, `LIVE_PASSWORD` | `live-smoke.yml` |
| `github-pages` | `main` and `v*` tags | none | `publish-user-guide.yml` |
| `winget` | `main` and `v*` tags | `WINGET_TOKEN` (Kelly's classic PAT, `public_repo`: write to all his public repos, and his admin role bypasses the rulesets) | `winget-submit.yml`, called by `quickmail.yml`'s `winget` job after each release (tag-only; it must pass `WINGET_TOKEN` by name, or the reusable workflow gets an empty string, #1006), or by hand (real submissions Kelly only) |

A job in an environment gets the environment's copy of a secret name if there is one, and the
repository's otherwise. **Never delete a repository secret** before its value
has been entered in its environment and a run there has proved it: deleting first breaks
signing, Google sign-in in released builds, bug reports, relay deploys and Live Smoke. GitHub
never shows a secret's value, so moving one means entering it again; the copies cannot be
compared afterwards. Fork pull requests run without secrets, and no workflow uses
`pull_request_target`. **Before giving anyone write access**, check the private notes on where
the secrets are and on the Live Smoke exposure (Live Smoke runs app code alongside the mailbox
password); both must be resolved first.

These protections lean on two repository rules as well, and neither may be loosened: the
**"Tags: admins only"** tag ruleset (otherwise a collaborator could push a `v*` tag and the
`github-pages` environment would admit their run), and **code-owner review on `main`**
(otherwise a collaborator could merge an edited workflow to `main` and the main-only
environments would hand it their secrets).

- **Pull requests, `main` pushes, CodeQL, the flaky hunt and the winget matrix read no
  secrets.** They compile against empty placeholder credentials written by
  `scripts/write-credential-partials.ps1`; nothing they run signs in to Google or files a bug
  report. Do not add a `secrets.` reference to any of them: whatever such a job can read, any
  collaborator can read. Release builds call the script with `-Release`, which fails the run
  if a value is missing rather than shipping an app whose Google sign-in silently fails.
- `BUG_REPORT_RELAY_KEY` is in two environments and **the two copies must match** — the app
  compiled in `azure-signing` sends the key the Worker deployed from `relay` checks.
- Every workflow declares its own `permissions:`; set the repository default token to
  read-only (Settings → Actions → Workflow permissions).

**A tag run waits for Kelly's approval.** Pushing `v<version>` starts `quickmail.yml`, whose
`build` job then waits on `azure-signing`. After Kelly says "go", approve **only the tag run he
asked for** — never a run on someone else's branch, never a `build-installer.yml` run you did
not start for him, and never by removing the environment's reviewer:

```bash
env_id=$(gh api repos/kellylford/QuickMail/environments/azure-signing --jq .id)
id=$(gh run list -R kellylford/QuickMail -w QuickMail -b v<version> --json databaseId -q '.[0].databaseId')
gh api repos/kellylford/QuickMail/actions/runs/$id/pending_deployments   # check it is the tag run, waiting on azure-signing
gh api -X POST repos/kellylford/QuickMail/actions/runs/$id/pending_deployments -F "environment_ids[]=$env_id" -f state=approved -f comment=release
```

The on-demand signed installer (`build-installer.yml`) waits for the same approval, because
it signs and can be started on any branch.
