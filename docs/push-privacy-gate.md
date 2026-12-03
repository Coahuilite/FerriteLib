# Push privacy gate

The scanner is adapted from the series' Mwah gate as of 2026-10-08. It scans
tracked text and names, commit/tag messages and author/committer identities,
reachable historical text, structured binary metadata and runtime-derived
personal tokens. Repository-specific history exemptions start empty.

**Accepted automation placeholder (maintainer decision 2026-10-09).** The
identity vector additionally accepts the exact literal
`worker <worker@localhost>` by case-sensitive full-string equality only. It is a
placeholder for automation commits, **not a GitHub noreply address**, and it
opens no localhost-domain, email-domain, display-name or pattern exemption: a
near-miss spelling (another name, another domain, a case change) is still a
finding, and every other vector — credentials, paths, messages, binary
metadata, runtime anonymity — is unchanged.

Run once in each clone: pwsh -NoProfile -File scripts/install-hooks.ps1.
The privacy audit has one implementation, `scripts/privacy-audit.mjs`.
The pre-push hook requires Node and runs the full-history audit, passing Git's
remote name, URL, and actual push records from stdin.
Shallow clones are blocked: run `git fetch --unshallow` before pushing.
For each updated remote ref it scans changed Markdown in `remote-sha..local-sha`;
for a new ref it scans commits reachable from the local SHA but not from known
tracking refs for that remote, only if the remote is named, has exactly one
push URL matching Git's hook URL, and has the same fetch and push address.
Comparison removes trailing slashes and the repository's `.git` suffix and
lowercases only the scheme and host. Direct URL pushes of new refs and unproven
address matches are blocked; use a named remote whose fetch and push URLs agree, fetch it, and
retry. Deleted refs have no outgoing commits. Every record is checked, and an
undeterminable range blocks the push. A later deletion of a Markdown file does
not remove an earlier offending commit from this review.

A dedicated GitHub workflow runs the full-history audit with fetch-depth: 0
on every push and PR, including version branches. The actual outgoing-range
document check belongs to the local hook, before transmission. Scanner success
is a privacy result, not gameplay, build or release acceptance. Existing build
checks retain their own scope.

For a local review: `node scripts/privacy-audit.mjs --full-history`.
The retained `pwsh -NoProfile -File scripts/privacy-audit.ps1 -FullHistory`
entry only maps parameters to Node and returns its output and exit code.
Stage newly added files before review so tracked-file scans include them; the
hook checks the resulting commit again before transmission. Manual
`-PrePush` / `--pre-push` adds release-oriented clean-tree/main/tag reporting
and checks changed Markdown in the configured upstream range when present.
It is not required for a normal version-branch push. Output suppresses matched
sensitive values.

Image pixels, including visible screenshot content, do not require manual privacy
review (maintainer decision 2026-11-07). Filename/path, credential, message/identity,
applicable reachable-history, binary-metadata and game-resource/payload gates remain
unchanged. Rendering, layout, export and interaction quality checks still apply.

**Known boundary:** tracking refs are local evidence of commits previously
published to that remote. A remote branch deleted since the last fetch may
still be tracked locally; the hook does not query the server. Run
`git fetch --prune` before pushing to refresh that evidence.

Compressed/opaque binary content is not fully covered by metadata scanning.
Historical binary metadata is not covered by the historical text vector. Findings
do not authorize history rewriting; resolve genuine leaks and classify false
positives explicitly.

Ordinary authorized pushes of an already-public version branch still run the hook and CI. They are not a
first-push of an unpublished line. Findings still do not authorize rewriting published history.

Scope for this change: privacy automation only. No product payload, release,
tag or settings data is produced or changed by the scanner or hook installer.
