# Experiment 0198: day1231 lazyWideD bounded Zod wide matrix and timeout boundary

Date: 2026-12-31 (Asia/Shanghai), day1231 / lazyWideD
- Migration note: migrated from read-only sibling `d31-dayProofD`; renumbered 0190→0198. Documentation-only bounded Zod boundary record; renumbered 0190→0198, no change to the AOT eight-case Zod gate.

- Audit note: docs-only record of frozen sibling evidence
  `artifacts/night/lazyWideD/`; no product, test, tracked-document or evidence file was
  changed, and no build or test was rerun while recording it.
- Status: **Initial wide matrix FAIL (`5/6` passed, one 40 s wall-clock timeout), with
  two later passing boundary rechecks; no performance claim.** The initial timeout remains
  the authoritative wide-matrix result and is not overwritten by the rechecks.

## Actual version

- Working tree base HEAD `e49f2c7178dedde2ae0302016d8abb90b5111f9b` plus the uncommitted
  lazy interface-member resolver implementation, tests and working documentation; the
  evidence build is identified by its binary hashes rather than by the clean base commit.
- Candidate AOT `tscs.exe`: `F2DD043D37E103320291B8A30C9AD0C87AB50B6567F87094AAF6FBDDCA3F621E`;
  candidate Core DLL:
  `85BE3EEF8BE1AEBCCDAAA9173E8298BC19F4FD420BB77A3F7ECA2C8BF79BBEC7`. Both hashes were
  unchanged before and after the wide run and both rechecks.
- Fixed oracle: `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe`
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (unchanged).
- Run host: actual CPU is AMD Ryzen 9 5950X.

## Inputs

- Six frozen bounded Zod cases: `v4-top-entry`, `v4-mini-index`,
  `v4-mini-classic-joint`, `usage-classic-minimal`, `usage-mini-minimal` and
  `usage-joint-minimal`; each has 90-91 files and `856,768-857,550` B, with unique recorded
  aggregate digests. Every input stayed unchanged; the timed-out case digest is
  `51B121A84E62772B76820C9E500ED033E5AF22EE4A07C60D14CE61E12F7DFF90`.
- Frozen inputs, generated Go baselines and candidate outputs live under separate paths.
  stdout was compared after CRLF-to-LF normalization; five passing cases are normalized
  exact, not raw-byte-equal.

## Limits and statistical boundaries

- One serial fixed-order pair per case (fixed Go, then candidate), with a **40 s
  wall-clock timeout per process (not CPU-time)** and both process and Windows Job Object
  memory caps at `1,536 MiB`. There is no interleaved repetition, confidence interval or
  randomized order, so elapsed times and peaks are single-run observations only.
- Timeout, memory-limit failure, non-matching exit/diagnostic count or non-matching
  normalized stdout rejects that case. A candidate exceeding time or memory cannot count
  as within limits even if a later rerun succeeds.

## Failure and boundary rechecks

- Initial wide run: `usage-classic-minimal` timed out at `40,273.3 ms`, exit `-1`, zero
  diagnostics and empty stdout while Go exited `2` with 2 diagnostics (first line TS2339 was
  absent). `timedOut=true`, while memory-limit flags were all false; peak process/job
  memory was `916,217,856 / 917,561,344` B, below the caps. This is the first failure and
  first diagnostic-difference case, so `allCasesPassed=false` remains recorded.
- Two later boundary rechecks of the identical AOT hash and unchanged input both exited
  `2` with 2 diagnostics, no timeout or memory-limit flag, and normalized stdout SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66` equal to Go. Recheck
  elapsed/peak-job readings were `21,977.2 ms / 1,222,303,744 B` and
  `23,730.7 ms / 1,223,036,928 B`. They show a run-boundary difference but do not erase
  the initial timeout or establish a stable timing boundary.

## Observations

| Case | Files / bytes | Initial wide result | Candidate elapsed ms / peak Job MiB |
| --- | ---: | --- | ---: |
| `v4-top-entry` | `90 / 856,768` | PASS, exit 2, 2 diagnostics, normalized exact | `24,415.0 / 1,151.5` |
| `v4-mini-index` | `90 / 856,773` | PASS, exit 2, 2 diagnostics, normalized exact | `12,192.0 / 144.2` |
| `v4-mini-classic-joint` | `91 / 856,998` | PASS, exit 2, 2 diagnostics, normalized exact | `30,143.5 / 1,177.1` |
| `usage-classic-minimal` | `91 / 857,419` | FAIL, 40 s wall-clock timeout, exit -1, 0 diagnostics | `40,273.3 / 875.1` |
| `usage-mini-minimal` | `91 / 857,220` | PASS, exit 2, 2 diagnostics, normalized exact | `14,030.6 / 144.9` |
| `usage-joint-minimal` | `91 / 857,550` | PASS, exit 2, 2 diagnostics, normalized exact | `29,261.3 / 1,177.0` |

- Five passing cases also matched empty stderr, diagnostic count and input digest, stayed
  under both caps and preserved inputs. The Go baselines all returned exit `2` with two
  diagnostics; no timing comparison is promoted to a performance claim.
- A separate diagnostic speedscope trace for a passing `usage-classic-minimal` run
  recorded `24,937.215 ms` and `222,772` events. Top inclusive entries included
  `TypeResolver.ResolveInterfaceMembers` and
  `InterfaceSymbol.InterfaceObjectMemberResolver.GetMembers()`; inclusive values nest and
  overlap throughout the profile, so this trace is a hotspot observation only, not timing
  evidence or proof of an optimization limit.

## Remaining

- The initial 40 s timeout remains open as a boundary failure; two successful rechecks do
  not prove deterministic completion. The wide evidence has no new r6/922 comparison,
  full xUnit run or speedup claim. Earlier focused and combined lazyPairD gates remain
  Experiments 0185-0186.
