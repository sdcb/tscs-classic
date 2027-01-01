# Experiment 0301: day0101 esmFinal qualified enum export= augmentation

> Integration provenance (2027-01-01): migrated from `j03-esm` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0301. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai), tscs 0.6.0 holiday sprint / `j03-esm` final review.
- Status: **Accepted uncommitted follow-up candidate** on base
  `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`, preserving Experiments 0297–0300 and
  their evidence. No commit, push, tag, release, version/config change, network,
  subagent, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  read-only frozen rc6-g2 AOT candidate SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New inputs, baselines, pre/post candidates, audits, TRX, and product hash proofs
  are isolated under `artifacts/jan/esmFinal/`.

## Confirmed review regression

- Reviewer input (`module: commonjs`, `target: es2015`, `esModuleInterop: true`:
  `a.ts` has `namespace N { export enum M { A } } export = N.M;`, `aug.ts` augments
  `./a`) was reproduced with all three artifacts. Fixed Go and frozen rc6-g2 both
  emit nothing; the 0300 pre-fix candidate emitted false `aug.ts(2,16) TS2671`.
- Pinned Go `internal/ast/symbolflags.go` defines
  `SymbolFlagsNamespace = ValueModule | NamespaceModule | Enum`, and
  `mergeModuleAugmentation` tests that mask after resolving `export=`. The C#
  `SymbolFlags.Namespace` already mirrors this definition, but qualified chains only
  accepted namespace binders. `ExportEqualsTargetHasNamespaceFlags` now keeps
  intermediate segments restricted to namespace binders, resolves the final segment
  to its exported/canonical value symbol, and accepts either a namespace binder or a
  value whose flags have `Namespace` (including regular and const enums).
- Negative controls keep `TS2671`: qualified class, const value, function, enum member
  (`export = N.M.A`), and imported merged-class target whose `M` is a class.

## Variant matrix and frozen-baseline note

- The 20-case matrix covers the original blind target, qualified enum with optional
  chain, export assignment before declarations, renamed import aliases, named/star
  re-exports, imported merged class+namespace, const enum, class/const/function/enum
  member negatives, class/function+namespace merged positives, and 0298–0300 controls.
- Result: **18/20** match fixed Go after the frozen-harness CRLF-to-LF normalization.
  All valid enum variants (local, optional, export-first, imported/renamed,
  named/star re-exported, merged class+namespace) are clean and match Go. Target
  `importnonexportedmember7` remains `a.ts TS1203` + `b.ts TS2595`.
- Two retained old property-diagnostic gaps account for the differences:
  `const-enum-qualified` has Go `a.ts(2,10) TS2475` while frozen/post-fix emit
  nothing (the false augmentation `TS2671` is gone); `enum-import-equals-alias` is an
  invalid `N.M` property chain with Go `a.ts(2,12) TS2339` plus `aug.ts TS2671`, while
  frozen is empty and post-fix emits only `aug.ts TS2671` (the augmentation result now
  matches Go; the pre-existing property `TS2339` is still missing).
- Frozen rc6-g2 `results.json` independently confirms the target `oracle.standardOutput`
  is exactly the two Go lines (`TS1203` + `TS2595`); its `oracle-diagnostics-match-baseline`
  difference records an additional historical baseline `b.ts(1,21) TS2497` that Go itself
  does not emit. The current post-fix candidate stdout matches the fixed Go oracle.

## Rejected experiments and scope

- **Rejected excluding enums from the namespace mask.** That contradicts pinned Go
  `SymbolFlagsNamespace` and fails every valid qualified enum case above.
- **Rejected treating every qualified value segment as namespace-like.** Intermediate
  segments still use namespace binders; `N.M.A`, class/const/function targets retain
  `TS2671`. Broad checker work for the retained `TS2475`/`TS2339` property diagnostics
  was deliberately excluded.
- Existing retained boundaries from 0297–0300 are unchanged: qualified class
  `export =` downstream `TS2305`/`TS2339`, `cycle-export-equals` `TS2303`, default+named
  `TS2614`, and the 0300 interface-only merged-namespace `TS2339` gap.

## Verification and hash-bound evidence

- Offline single-node Release build (`-m:1 -nr:false`,
  `-p:UseSharedCompilation=false`): **0 warnings / 0 errors**.
- Final product binding: `Core` DLL, CLI Core copy, and test Core copy are byte-identical
  with SHA-256 `8068448E5B77AC2243513B6C4F19D1C0CE58E6DD9EA1A17FD0355172402F4DDD`;
  managed CLI apphost `BF01AF5144185266AA9E98591FD395C6851EA59870610E5C319CF0E5E5E00C7D`;
  tests assembly `A5A588E7E708DA7751D8454160A1858D14C7659A19D798DA1B49EBB33B8F6AD2`.
  `artifacts/jan/esmFinal/audits/product-proof.json` SHA-256
  `41F390D7948D53A17B4E7776FDD21ACCE213003B946B9598119F184042B4D521`.
- Permanent regression class `EsmExportEqualsImportRegressionTests`: **27/27**,
  0 failed, 0 skipped; TRX SHA-256
  `D0C2B042B44974C4969547D3015F91426E73B27003B9BED908EFC8D333CAAE91`.
- Adjacent targeted cohort: **128/128**, 0 failed, 0 skipped; TRX SHA-256
  `7801EDF99B61AD5C569DD5BDE2A4B69D75812FA9498797B28730B9F49957BBDB`.
- Matrix audit SHA-256
  `DE811B4B14EE2F1564E98883398BB8D408EF73699DD4CCC04665E11B739ADD80`.
- Evidence map under `artifacts/jan/esmFinal/`: `inputs/`, `baselines/go/`,
  `baselines/frozen-rc6-g2/`, `candidate/pre-fix/`, `candidate/post-fix/`,
  `test-results/`, `audits/matrix-post-fix.json`, `audits/product-proof.json`, and
  `scripts/`.

## Limits

- No full xUnit, AOT build, blind105/official949/TypeNeg rerun, R6, or performance
  sample was run; aggregate gate counts and performance are not claimed.
