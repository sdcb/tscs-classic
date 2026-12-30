# Experiment 0144: night14 release and Watch boundary documentation correction

- Date: 2026-12-31 (Asia/Shanghai), night 1231 / docsB.
- Status: **Accepted docs-only correction — no product or test change.** Migrated the exact uncommitted `../n31-stateDocs` changes to `README.md`, `STATE.md`, and `docs/developer-guide.md`; source artifacts and prior evidence remained read-only. Commit `c51f5d8`; combined gate is Experiment 0146.
- Exact migrated files (SHA-256 identical to the source worktree): `README.md` `81C9ABB8431965D1E0A7D78D9F72DF72892ED1E29A6A8C05C6992ACDDE1C9491`; `STATE.md` `83656DC90FB28052BFA7BB64004162D7B733B4DA44DE0F8D45A0B35CEB8C8B33`; `docs/developer-guide.md` `FB2D9C0BB5BB6B6062F986A7BA28C1915CEB489C670BBDE5A84511FD69E1E31D`.

## Corrections recorded

- Distinguishes the published `v0.4.0` CLI (single-shot compile/check/emit) from unreleased `main` source builds that add the bounded in-process `-w/--watch` mode; avoids presenting unreleased Watch/LSP/incremental tooling as part of the published release.
- Documents Watch boundaries accurately: compiler options come only from `tsconfig.json`; other CLI compiler overrides, source-file mode, and `--noEmit false|null` are rejected with TS6370; default Watch emits changed bytes through the byte-compare writer and retains stale outputs; `--watch --noEmit --incremental-local` is diagnostics-only and writes no emit or `.tsbuildinfo`.
- Records the local main snapshot label `6aee05c` (historical source snapshot) through Experiment 0134 with links to Watch, fail-closed reuse, prepared-graph/LSP/session records; no post-release performance claim.
- Replaces stale real-project wording: Hono is eligible under its fixed explicit `types` closure and exercises real source reuse with cold/warm diagnostics, library order, and callback equality; Vue remains conservatively `SessionIneligible` at the unresolved/dynamic `estree-walker` edge with zero source-skip generations; full `ts-essentials` remains checked as a unit while its derived subset shows partial skip; routing-controllers retains its prior boundary (Experiments 0098, 0099, 0131).
- Developer guide adds the accepted combined-gate links through 0134 and the real-project incremental boundary. All changes are documentation-only; no compiler, CLI, host, test, baseline, or deployment behavior changed.
