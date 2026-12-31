# Experiment 0238: day0101 join2 strict Go spelling-test correction

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0218; it is assigned anchor Experiment 0238 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night / `p06-join2`.
- Status: **Accepted test-only correction; product source unchanged.**
  The three existing `ContextualMembersWave4Tests` assertions that expected TS2339
  for a Go TS2551 spelling suggestion are corrected in place, preserving all original
  inputs and the original single-diagnostic/coverage shape. Four new Facts cover
  distance/length/short-name boundaries, declaration-order ties, non-leaking
  union/static/index candidates, and protected-member shadowing/receiver visibility.
  Targeted verification passed **28/28** and the previously failing predicate/namespace
  superset passed **249/249** (245 old + 4 new Facts), 0 failed, 0 skipped.
- Provenance: working tree HEAD `af31149` on baseline `30e7774` with the prior
  uncommitted joinCheck overlay intact; pinned Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Evidence is isolated under `artifacts/night/join2/` with inputs, candidate outputs,
  and Go/baseline outputs in separate directories. No network, full xUnit, commit,
  merge, push, release, tag, deployment, configuration, or version change was made;
  R6 was not repeated per the join2 instruction.

## Go per-case evidence and corrected assertions

- `existing-getter-callback` (line 7:51): Go emits TS2551
  `Property 'toFixed' does not exist on type 'string'. Did you mean 'fixed'?`.
  Baseline `30e7774` emitted TS2339 plus a redundant continuation line; narrow2 and
  joinCheck emit the Go TS2551 top line but retain that continuation line. The
  existing dictionary expectation is corrected to TS2551 with the Go top-line message
  fragment, preserving its input and `Assert.Contains` coverage.
- `existing-namespace-forward` (line 3:16): Go emits TS2448 and TS2454 on
  `objectKeys` at line 2:25, then TS2551 on `toFixed` at line 3:16. Baseline emitted
  TS2339 for the callback body; narrow2 and joinCheck emit TS2551. The Fact now expects
  TS2551 and the exact Go callback-body message while retaining its original input,
  `Assert.Single`, and namespace-forward coverage.
- `existing-normalized-array` (line 4:50): baseline emitted TS2339; narrow2 and
  joinCheck emit TS2551 with the exact Go message. Both code and message are corrected
  to the Go result.
- Per-case normalized stdout, diagnostics, and executable hashes are recorded in
  `comparisons/go-case-evidence.json` (SHA-256
  `C00E739F80DF23958EC074D87BAC9C310831791F6B90C8BC352D78978DEC65E7`).
  The narrow regression file changes only by appending **183 lines** after its
  original end (0 removed/modified lines); all old test inputs remain intact.

## Added boundary, no-suggestion, and shadowing coverage

- Distance boundary: `abcde` vs `abcye` gives TS2551 `Did you mean 'abcde'?`;
  the two-substitution `abcyz` stays TS2339.
- Length boundary: `abcdefgh` vs `abcdef` gives TS2551; `abcdefghi` vs `abcdef`
  stays TS2339.
- Short-name boundary: candidate `ab` suggests for case-only `AB`, but does not
  suggest for `ac` (TS2339).
- Tie ordering: `bazzz`/`barzz` accessed as `bauzz` selects the first declaration;
  reversing declaration order selects `barzz`.
- Negative leakage: a property on only one union constituent stays TS2339 with the
  Go nested-member message; static-only members do not suggest for instance access
  and vice versa; a number-only index signature does not suggest a string property.
- Shadowing/accessibility: a protected override is suggested inside the derived class
  but excluded for an outside receiver (TS2339); inside a derived class a protected
  member is suggested for a derived receiver but not for a base-typed receiver.
- All 18 suggestion-probe cases, 6 follow-up boundary cases, and 4 declaration-order
  cases match fixed Go in exit code, diagnostic headers, and LF-normalized stdout
  (same evidence file). Existing TS2339 assertions for inaccessible members, distance
  misses, destructuring, and non-common/cross-side access remain in place.

## Residual review and minimal reproductions

The display/missing residuals found during the earlier joinCheck audit are
**pre-existing in baseline `30e7774`**, not introduced by narrow2:

- **Union/intersection extra continuation line:** Go emits one TS2551 line for
  `min-tuple-filter` (`values: [string, ...string[]]` then
  `values.filter((option) => option.toFixed())`). Baseline already emitted TS2339
  plus the redundant nested `Property 'toFixed' ...` line; narrow2/joinCheck change
  only the head code/text to TS2551 and keep the pre-existing continuation. Full
  outputs and classification are in `audits/residual-audit.json` (SHA-256
  `994C6C7F94BA9E4C5272AA1386687E7B878471FD78FE62266A8A8ADB39482264`).
- **Namespace forward-reference missing diagnostics:** for
  `export namespace util { export const value = objectKeys({ a: 1 }); export const objectKeys = (value: { a: number }) => value; }`,
  Go emits TS2448 and TS2454 at `objectKeys`; baseline, narrow2, and joinCheck all
  exit 0. This is a pre-existing checker gap outside the test-only correction scope.
- No other new real regression was found. Product sources were not modified in join2;
  the two residuals are retained for a separately authorized product follow-up.

## Verification and a4 migration patch

- Offline single-node incremental test build (`-m:1 -nr:false`, shared compilation and
  build servers disabled): exit 0 (`logs/test-build.exit.txt`).
- Targeted serial xUnit: `join2-contextual-and-narrow` **28/28** (`metadata.json`
  SHA-256 `597C56184E0BBBF0929FE342895273D307A5F6A0FED39CF8607AB9739158C717`);
  `join2-predicate-namespace-superset` **249/249** (`metadata.json` SHA-256
  `52203739BCD97A9423040DD3A7C68A1361A1E94B9B1F02ECDB9538F97FE756D8`).
- Independent test-only patches for a4:
  - `artifacts/night/join2/patch/join2-tests-incremental.patch` (SHA-256
    `C17FEE3585DA7108FCD859F2AA40C40B5BB323A39BE9E3F19786AE4760EC8B64`) applies
    to a tree already carrying the joinCheck sibling tests.
  - `artifacts/night/join2/patch/join2-tests-full-from-af31149.patch` (SHA-256
    `8DCF20907A0F9CBFCDD59623705AEE3B5637EB80745DA8D58392863B00616CE2`) applies
    to the test-file state at `af31149` and includes all 3 new sibling test files
    plus the corrected ContextualMembersWave4Tests assertions.
  - Both patches pass `git apply --check --reverse` against the audited worktree and
    contain no product, configuration, or version changes; manifest at
    `artifacts/night/join2/patch/manifest.json`.
- Remaining: the two pre-existing residual mechanisms above; earlier combined-candidate
  residuals (blind105 13 fail/16 skip, official949 65 fail/130 skip, TypeNeg 49/60,
  R6 Vue 31/Hono 38) are unchanged and were not rerun in join2. No performance claim.
