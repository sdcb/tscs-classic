# Experiment 0216: day1231 anchor a1 combined migration gate

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / a1.
- Status: **Accepted combined gate; all three migrated items retained.** Gate HEAD
  `ea42004` (product commits `c71fadc`, `99a6726`, `46c6296`; `ea42004` only normalized
  0213's trailing newline) passed the complete serial main and extended gates against the
  read-only adjacent `anchor/runs/g1` baseline recorded at product `30e7774`. No regression
  required rollback; no version, product identity, push, release, tag, deployment or
  configuration change was made, and no performance claim is made.
- Provenance: pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Shared frozen day11 inputs (212 manifest entries) and the `usage-classic-minimal` input
  remained read-only and were addressed by absolute path. All new evidence is isolated
  under `artifacts/night/a1/`; inputs, baselines and outputs stay separate.

## Item migrations and combined review

- **0213 / `p06-lsp`:** item commit `c71fadc` migrates `ProjectSnapshot`, `ProjectAnalysis`,
  `IncrementalSemanticSession`, the lifecycle count/fallback test and the real-stdio
  long-session completion/refresh/cancellation test. The five tracked files are byte-identical
  to the read-only sibling. Immutable captured union counts are layer-local; each view keeps
  its own concurrent fallback state; `NotCapturedQueryCount` uses `Interlocked`/`Volatile`.
  Item targeted cohort **208/208** passed in this tree.
- **0214 / `p06-zMem`:** item commit `99a6726` migrates the stack/`ArrayPool<char>` -based
  flat canonical key writer and three identity-key tests. Key text, length prefixes,
  separators, tuple modifiers, cycle/depth markers and `RuntimeHelpers.GetHashCode` identity
  discriminators remain identical; equality still uses the full canonical string. Rented
  buffers are per-call, cannot escape the `ref struct`, and return in `finally`; no mutable
  buffer is shared across threads. The 23-test cohort (identity-key writer, key-instantiation
  bounds, thread-static lifetime/cache release, alias-cache clearing) passed **23/23** including
  parallel checks. Source and new test are byte-identical to `p06-zMem`.
- **0215 / `p06-zRel`:** item commit `46c6296` migrates exact identity-hash comparers and
  lazy probe-first polymorphic-`this` substitution. Comparer equality remains strict
  `ReferenceEquals`; only the dictionary bucket hash is cached atomically with
  `EnsureIdentityHashCode`. `ContainsPolymorphicThis` checks mapping-key presence, keeps
  `GetDerivedThisType()` lazy, and calls the known-affected substituter only after a positive
  probe; the two semantic negative tests preserve inherited/generic `this` mismatches.
  Targeted lazy-resolver/polymorphic-`this` cohort **11/11** passed. All three modified files
  are byte-identical to `p06-zRel`.
- Original sibling tool sources (15 files, including the allocation probe and R6/Zod harness
  scripts) were copied verbatim with SHA-256 verification into
  `artifacts/night/a1/scripts/provenance/` with `manifest.json`; no old evidence was edited.
  The existing 0213/0215 rejected-attempt records remain preserved, and the combined run
  found no new regression requiring rollback or quarantine.

## Combined main gate (`artifacts/night/a1/runs/g1`)

| Gate | Result | Key evidence |
| --- | --- | --- |
| Offline single-node Release build | exit 0, 0 warnings / 0 errors | `build/solution/` |
| Serial full xUnit | **4,631/4,631**, 0 failed (4,624 baseline + 7 new tests) | `test-results/full-serial/full.trx` SHA-256 `20B981EFED16B4301B7A0575C73F0EAAD0DD2434BF111275C5B3DAF9FBDF6B08` |
| IncrementalTargeted | **63/63**, 0 failed | `test-results/targeted-incremental-host/metadata.json` |
| Local Native AOT | **19,942,912 B**, SHA-256 `311EE63A8B43E55C5391CA1D0A3F4A8F1C32421DBEFC33D4B18F661053712277`, `Version 0.5.0` | `publish/win-x64-aot-g1/tscs.exe`; metadata `8A6D5374354206CC0EA788F668D878C503C1CEFE5E3AA81FFDF2152C50126868` |
| TypeNeg 60 | **49/60 Go-exact**, unchanged vs `anchor-g1`; candidate projection **60/60**, +0/-0 | `type-neg/gate.json` SHA-256 `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30` |
| Blind 105 per-case | **74/15/16**; raw stdout **81/89 executed**, 8 mismatches, 16 double-missing skips excluded; candidate/oracle/status **105/105**, changed 0 | `audits/blind105-per-case-audit-v2.json` SHA-256 `928B59FD9E2AB30DDC653AA4121207D8239455EE914663EA27E3164F63C49BF8` |
| Official 949 per-case | **754/65/130**; raw stdout **819/819 executed**, 130 skipped excluded; projections **949/949**, changed 0 | `audits/official949-per-case-diagnostics-v2.json` SHA-256 `0FB9940C0083628AC39A109D79F3B6DF3B3E872B5398D941A84A580ADA5900EF` |
| R6 check/emit | Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0** in both passes; strict zero change vs `anchor-g1` and `scopePatchD g1` | `r6-check-default/`, `r6-emit-default/`; full compare vs `anchor-g1` `49E62938097D58B9F9537ED7F08181433312198767F123649CE543B338D918CB`; vs `scopePatchD g1` `3442C7AFBC430026FD7C5FFE6472E4CB5D7CFD11D5274D874C4E88B709E069A6` |
| R6 direct-Go artifact audit | **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed, 0 regressions | `audits/r6-artifacts-direct-go-v2.json` `B101F6911E435424DB2E4F4FDF8C707A9E23820D5D544D4753FF6D10EC3BC95C`; vs `scopePatchD g1` `F69DCCB3B27AF5C6EEA8F3DE7D3A956AA445C9F4AB5562CF863444955CBC803F` |
| Probes | night-order **9/9**, emit **3/3**, alias **6/6** equivalent to `anchor-g1` | `probes/` |
| LSP / Watch host smokes | both PASS | `smokes/summary.json` SHA-256 `0745394CC464885ECB1340F8DBD0F32226E432AE6E55BDFCDF1E5442CF2960F0` |
| Adjacent + rollup audit | **33/33 PASS** | `audits/adjacent-round-audit.json` `E82518FDB451232B4048B18DC258F87E4188C118D3FA7BFDE728FAB65B10FB68`; summary `19527BCA752B8A8F87AFBBE26797F0DD0029EBF648DC0C2A6E8ABE23772699B1` |

## Extended gates (`artifacts/night/a1/runs/g1/extended`)

- Real Vue six-generation: five Incremental/local reuses, callbacks
  **14/14/28/28/14** after the 163-callback baseline, shadow **0**, **33** diagnostics, 123
  reused sources; cold/warm/library equality true. Summary `5A44B4CA8182AAFDB297205C0DC16A4AF60C7F6B7CADDBFB6D793195BE7CF208`.
- API break/recovery: diagnostics **33,50,33,141,33,37,33**, each state one conservative
  **163**-callback pass, shadow **0**, `localReuseApplied=false`, equality true. Summary
  `6086D1D33C64696D9C4E66DC531C5D88F8229B6C43C05EA8B255DBE4F6EC5D0A`.
- Real Hono six-generation: **6/6 PASS**, diagnostics **39,39,39,39,40,39**, cold callbacks
  204 each, warm **204→63→32→12→203→203**, 47-library order equal, consistency true. Report
  `72A255FB886FC54D2CEE283AC8E9583C8EFF52C4F9C1BBE392D326551CBC1FE7`.
- 320-step observer: default **6/345/3,477** (`517153584EACBE54F6E30DDC694CFB04F4A21FD2EEAAF67132A2C9FF9ED7441A`),
  local **7/351/3,544** (`0DA0F8D380082BA0872A1011CFC76AF7B3E7A12AFE73054280098B1C3C82B7C2`), both passed with 0 failures.
- Bounded AOT Zod **9/9** under **1536 MiB process + 1536 MiB Job / 40 s**: the eight
  preserved cases plus `usage-classic-minimal`. All exited 2, matched fixed-Go normalized
  stdout, left inputs unchanged, attached the Job, and avoided timeout/OOM (peaks 1,159.0 MiB
  process / 1,160.3 MiB Job); raw stdout exact **0/9** only from Go LF vs candidate CRLF.
  `usage-classic-minimal` specifically reported 2 diagnostics with normalized exact stdout.
  Evidence under `artifacts/night/a1/aot-zod-g1/`; rollup `a1-summary.json` SHA-256
  `41477AD51D2F862A073E0494EDFBC0920E91E947B4580F1AB4CF994911A8A36E`.

## Boundaries

- All three items were expected to be non-semantic. Strict adjacent results confirm zero
  changed cases and zero regressions in TypeNeg, blind105, official949, R6 diagnostics and
  922 artifacts; only the expected +7 tests and new local AOT hash differ. `git diff --check`
  passed from `3ddc7f8` and `30e7774` to the gate HEAD.
- Retained residuals remain TypeNeg 49/60, blind105 15 fail / 16 skip plus 8 raw mismatches,
  official949 65 fails, R6 Vue 33 / Hono 39; bounded Zod coverage is not a claim that all Zod
  passes. No quiet-host performance claim is made.
