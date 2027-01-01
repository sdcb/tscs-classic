# Experiment 0255: day0101 j03-anchor integrated gate and frozen jan blind100 audit

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-anchor` a1 integration.
- Status: **Accepted local integration and full serial gate.** Gate implementation HEAD
  `a6c5161769c3c096b9032332508143d083dd0107` on `holiday/j03-anchor`, based on
  `8500b3e`. Version remains **0.6.0**; no push, tag, release, version change, or
  performance claim was made. Product and test changes were limited to the approved
  sibling final diffs; the only intended change on the new independent blind100 is the
  `scannerES3NumericLiteral1` crash repair.
- Provenance: fixed Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  `rc6-g2` reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were unchanged.

## Migrated approved changes

- `j03-qa`: retained the Experiment 0249 scanner EOF guard and Experiment 0250 TS1124
  empty-exponent correction (two-line `Scanner.cs` change plus two permanent Scanner tests).
- `j03-watch`: retained both rounds as renumbered Experiments 0251 and 0252 (originally
  branch-local 0249/0250): external extended-config directory rebind and follow-up
  invalidation of retired external watcher handles.
- `j03-host`: retained both rounds as renumbered Experiments 0253 and 0254 (originally
  branch-local 0249/0250): capability-gated dynamic watched-file registration, lifecycle-safe
  response routing, and review hardening.
- History index entries mark the original branch numbers. Rejected alternatives and
  superseded expectations remain in the migrated records; no old record was removed.

## Minimal verification

- Offline single-node Release restore/build using local NuGet cache only,
  `-m:1 -nr:false -p:UseSharedCompilation=false`: **0 warnings, 0 errors**.
- Scanner EOF/empty-exponent, Watch replacement, and LSP dynamic-watched-file targeted
  tests: **17 unique cases passed** (2 Scanner + 2 Watch + 13 LSP theory/fact cases), 0 failed,
  skipped, or invalid. TRX evidence is under ignored `artifacts/jan/a1/minimal/`.

## Full serial gate (`j03-a1-g1`)

- Existing `artifacts/jan/gate` derived adjacent baseline
  `baseline-0.6.0-rc6-g2-j03a1` (pins SHA-256
  `AC4C8571B2A330D86DB2B3A3150364EF0A9353EEA17D65EF9C2BA230E042F4EC`) for clean HEAD
  `a6c5161`; new evidence stayed under `artifacts/jan/gate/runs/j03-a1-g1/` and no old
  round was overwritten. Preflight passed **26/26**.
- One Native AOT candidate was built: **20,074,496 bytes**, SHA-256
  `40D308C83865A03040DC696098567F59670D69BE99BC7324203B32E4D7AD3FBF`, reporting
  `Version 0.6.0`.
- Serial full xUnit: **4,742/4,742 passed**, 0 failed, 0 skipped (4,725 rc6-g2 baseline
  plus 17 approved Scanner/Watch/LSP cases). TRX SHA-256
  `0BF5FC0E7F887FF04F4B82DDD533CF9E5C109437688AECD4235697813D79CD02`.
- Strictly adjacent rc6-g2 parity: TypeNeg **59/60**, zero changes; blind105 **76/13/16**,
  executed non-skip raw stdout **83/89**, all **105** projections identical; official949
  **754/65/130**, executed non-skip raw stdout **819/819**, all **949** identical; R6
  Vue **23** / Hono **31** / routing-controllers **0** / ts-essentials **0**, check==emit,
  **922/922** direct-Go artifacts (461 JS + 461 map), zero additions/changes/removals.
  Main adjacent audit passed **33/33** (SHA-256
  `6C6ACCBCC461E2ECFE5B58BD8AC8BB1A74D3C87CC148713BE94609DADEF2F485`).
- Extended gates passed: Vue six generations keep diagnostics **23**, callbacks
  **163,14,14,28,28,14**, reused sources **123**, shadow 0; Vue API break diagnostics
  **23,40,23,133,23,27,23**, callbacks **163** each, shadow 0; Hono six generations
  diagnostics **31,31,31,31,32,31**, cold **204** each, warm **204,63,32,12,203,203**;
  320-step observer default **6/345/3,477**, local **7/351/3,544**, zero failed assertions;
  Zod **9/9** under **1536 MiB process+Job / 40 s**, worst peaks 885,325,824 process bytes /
  886,681,600 Job bytes; stripped Vue remains **7 / 30 / 23 residual extras**; real replay
  remains `ky` **6**, `react-hook-form` **27**, **62/62** and **120/120**, with R6 922 +
  new 182 = **1,104** byte-identical artifacts; LSP and Watch smokes pass. Extended summary
  SHA-256 `C150DDD035865F35247391D7CBCC92E4BEF2ADF3B09EB3E4476AD6BDA8DA1254`.
- Retained tooling failure and recovery: the first extended wrapper reached StrippedVue,
  then stopped before RealReplay because the ignored gate migration lacked the existing
  read-only `scripts/provenance/real/replay-frozen-projects.ps1` helper. The failure logs
  remain in place (`extended.exit=1`, `real-replay.exit=1`). The exact helper was migrated
  (SHA-256 `595FDCDDBF852E7EFF6C72F9FDA36223C9214CE1A6A277A6C1F92F78D199EA8F`), and only
  `RealReplay,Audit` was resumed against the same AOT and round: `real-replay-r2.exit=0`,
  `audit-real-replay.exit=0`, and the final extended summary passed. No product logic,
  expectation, frozen input, or old evidence was changed during recovery.

## Independent jan blind100

- Frozen corpus `jan-qa-blind-20270101-v1` comes from the read-only `j03-qa` worktree
  `artifacts/jan/qa`: 100 static `mode=check` cases, ten disjoint strata of ten selected by
  the documented SHA-256 seed order from the pinned official compiler/conformance inventory,
  excluding frozen blind105 and official949 sources before selection. The frozen manifest,
  selection lock, selector, and checksum list were retained under ignored
  `artifacts/jan/a1/blind100/`; no case was reselected, skipped case removed, or input edited.
  Public hashes: manifest `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`,
  selection lock `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`,
  selector `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`.
- The read-only `j03-qa` qa2 `run-02/results.json` baseline was recomputed from raw
  per-case records: **67 pass / 29 fail / 4 skip**, 96 executed, 1 candidate crash, 1 invalid
  candidate output, raw stdout 70/96, raw stdout+stderr pair 69/96, parsed diagnostics 70/96,
  exit code 85/96. Its historical summary numbers were not used as the comparison source.
- This round's AOT ran the unchanged manifest once under `artifacts/jan/a1/blind-runs/run-01/`:
  **68 pass / 28 fail / 4 skip**, 96 executed, 0 candidate/oracle crashes, 0 invalid inputs,
  0 invalid candidate/oracle outputs, 4 unchanged `custom-lib-fixture` skips, raw stdout
  **70/96**, raw stdout+stderr pair **70/96**, parsed diagnostics **70/96**, exit code
  **86/96**. Raw stdout 70/96 alone includes the repaired case because both stdout streams
  were empty in the old crash; pair and exit counts distinguish the repair.
- Per-case substantive diff against qa2 (excluding only duration/workDirectory) contains
  exactly one changed case: `janqa/parser-grammar/scanneres3numericliteral1-06ddcde1`.
  Old: fail, exit `-1073740791`, 1,229-byte stderr, 16 unparsed lines. New: pass, exit 0
  matching oracle, 0-byte stderr, 0 unparsed lines, raw stdout/stderr both exact. All other
  99 case projections are identical, including inputs, configuration, oracle output,
  candidate raw output, diagnostics, checks, and skip records.
- Run and audit hashes: invocation `E1249DF7455C7B7326D6E9823BBCF87D34EBD10A923BE24BD8D420A7321ADFD7`,
  results `DF507B04D95056AAD6072FF442FF4D3DF66C905396DEC28547A848754A6B62B8`,
  audit `5DE64BC24BA3B126068F79D4FC6C9A37D28BCCF02AF1C4B51D5B9CED08BC9885`.

## Retained rejections and boundaries

- Rejected: reselecting or dropping the four `custom-lib-fixture` skips, treating raw stdout
  alone as full output equivalence, rewriting the qa2 baseline, or excluding the crash case.
- Rejected: weakening existing frozen gates or changing the rc6-g2 reference to absorb a
  difference. All existing gate metrics remained identical.
- Retained: initial failed extended attempt, all predecessor branch histories (including
  superseded hypotheses and rejected alternatives), and all frozen rc6-g2 evidence.
- Residuals remain unchanged: TypeNeg `056-cycle-target-index-any` (59/60), official949
  65 failures / 130 skips, blind105 13 failures / 16 skips with 6 executed raw mismatches,
  R6 Vue 23 / Hono 31, stripped Vue 23 extras, `ky` 6, `react-hook-form` 27, and the new
  blind100 28 failures / 4 skips. No performance conclusion is drawn from this correctness gate.
