# Experiment 0270: j03-negFinal primitive-like apparent members across intersection property order and forms

> Integration provenance (2027-01-01): migrated from the `j03-neg` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0270. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), `j03-neg` independent `negFinal` follow-up slice.
- Status: **Accepted uncommitted follow-up candidate**. The review's reversed-order and
  string-literal regressions are reproduced and fixed by a complete missing-property
  pre-scan plus primitive-like apparent property resolution in the main intersection pass.
  A 17-case matrix covers source display names, property order, aliases, primitive/literal
  forms, and positive/negative paths. Experiments 0266-0269 remain unchanged.
- Provenance: base HEAD `8500b3e` plus the uncommitted Experiments 0266-0269 candidate;
  pinned `typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 baseline
  SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Scope: no commit, push, tag, release, version change, AOT publish, full xUnit run, network
  source, GPU use, or performance sample. New probes, audits, and logs are under
  `artifacts/jan/negFinal/`.

## Confirmed regressions

1. **Length-first order re-counted an existing apparent property.** For
   `interface Target { length: number; missing: string }` and
   `declare const s: string & { z: number }`, the pre-fix candidate emitted
   `TS2739 ...: length, missing`. The frozen baseline emitted direct TS2741 for `length`, and
   fixed Go emitted outer TS2322 with only `missing` in the chain. The new pre-scan only
   checked target properties after the first missing one, while the main property pass did
   not consume `string.length`.
2. **String-like literals were omitted from apparent members.** With `"x" & { z: number }`
   and target order `{ missing; length }`, the pre-fix candidate emitted
   `TS2739 ...: missing, length`; the frozen baseline reported only `missing`, while fixed Go
   again used its outer TS2322 chain with only `missing`. The pre-scan checked only
   `PrimitiveType`, excluding `LiteralType` and other primitive-like flags.

The actual fixed-Go output for primitive-like intersection missing properties is an outer
TS2322 diagnostic plus an inner TS2741 message. Direct TS2741 on the frozen baseline and
candidate is a pre-existing diagnostic-shape boundary; this slice fixes the missing set,
property-order dependence, apparent value resolution, and false positive/negative paths
without a broad error-chain rewrite.

## Accepted changes

1. **Primitive-like apparent property resolver** (`TsType.cs`).
   `TryGetPrimitiveLikeApparentPropertyTypeForRelation` maps primitive members through the
   existing primitive apparent types and maps remaining StringLike, NumberLike (including
   numeric enums), BigIntLike, BooleanLike, and ESSymbolLike members by TypeFlags to the
   existing wrapper apparent objects. It resolves both property type and optionality, using
   the existing string-apparent resolver when active. This follows pinned Go
   `getApparentType` and `getPropertyOfType` behavior for intersection constituents.
2. **Complete missing-property pre-scan before type comparisons** (`TsType.cs`).
   `IsIntersectionAssignableToObject` resolves target properties once and computes every
   missing required property across the full target, using object members, primitive-like
   apparent members, array/tuple apparent members, and function-like synthetic members.
   Missing properties are reported before present property types are compared, matching Go
   `propertiesRelatedTo` calling `getUnmatchedProperty` first. The existing Go boundary of
   listing all names through five and truncating above five is preserved.
3. **Main property pass consumes primitive-like apparent values** (`TsType.cs`). Apparent
   property types and optionality now join array/tuple apparent values during property type
   comparison. This prevents accepting an incompatible apparent property and enables valid
   combined sources such as `string & { missing: string }` to satisfy
   `{ missing: string; length: number }`.

## Matrix and baseline comparison

- Matrix size: **17 probes**, covering primitive `string`, string literal `"x"`, both
  target orderings, source type aliases, a type alias on the literal, target alias display,
  length-only positives, combined-object positives, primitive length type mismatch, missing
  precedence over type mismatch, and an explicit object length control.
- Pre-fix audit (`pre-fix-matrix-v2.json`): candidate matched Go on **1/17**, baseline
  matched Go on **1/17**, pre-fix candidate matched baseline on **10/17**.
- Final audit (`post-fix-matrix.json`): candidate matched Go on **7/17**, candidate matched
  baseline on **7/17**, and candidate changed from baseline on **10/17** while all **17/17**
  exit statuses matched Go.
- Baseline-to-candidate improvements include reversed primitive/literal order now reporting
  `missing` rather than `length`, primitive/literal length-only targets exiting 0,
  primitive/literal/alias combined positives exiting 0, primitive apparent length type
  mismatch producing Go-identical TS2322 `Types of property 'length' are incompatible`, and
  missing-property precedence remaining intact.
- The ten matrix text mismatches against Go are the same pre-existing direct-TS2741 versus
  outer-TS2322-chain shape when the missing set is non-empty. Missing names, their order,
  source aliases (`Source`), literal display (`"x" & { z: number; }`), and target aliases
  match Go's diagnostic content.

## Rejected and not adopted

- **Fixing only reversed `PrimitiveType` ordering (not adopted).** The literal probe showed
  the same bug in `LiteralType`; a shared primitive-like helper and complete pre-scan were
  required to avoid per-type/per-order patches.
- **Skipping type comparison for apparent properties (not adopted).** The length-only
  mismatch probe requires resolving `string.length` as `number`; it now matches Go's TS2322
  property incompatibility exactly.
- **Rewriting Go's outer TS2322 error chain for all missing primitive intersections (not
  adopted).** That shape already differs on the frozen baseline, so only the new semantic
  regressions were fixed and the old boundary explicitly recorded.
- **Changing the old single-object five-missing formatter (not adopted).** It remains the
  separately recorded boundary from Experiments 0268-0269.

## Evidence

- **Permanent tests:** `IntersectionPrimitiveApparentRelationRegressionTests` now has
  **8/8 PASS** Facts, including five added in this round for order reversal, both literal
  orders, aliases/display names, combined positives, apparent type mismatch, and missing
  precedence. TRX SHA-256
  `34D46A9BF2E4580ACFDE45CE6C59F0FEC7C1AACBCDB1110B4A83F722C54373C2`.
- **Targeted xUnit:** `PolymorphicThisCycleRegressionTests` **40/40 PASS**, TRX SHA-256
  `F475FF4E3B53E13D8628F998DB7305633407653BD01A2B61D630575819F60BA4`; expanded adjacent
  relation/index/diagnostic cohort **97/97 PASS**, TRX SHA-256
  `B9911B6FA6F908333652A478D924F5E11391A1B432BB4DEF51B62D7C31698B9C`; heritage/merge
  cohort **63/63 PASS**, TRX SHA-256
  `33C62CAE7D92ADC28F113A4BC614CA05AA23FE337716297B7FE431E6E9298DB7`; primitive/intersection
  related classes **43/43 PASS**, TRX SHA-256
  `BF38D9D78D1D8A6B87C16BB04D87562EC786694DA66CD77B70C36C5AB3041939`. Zero skipped.
- **Matrix audits:** pre-fix SHA-256
  `5805D4121DE04392FA4A5E3CB9A68672CB454F0D0D9B247681F9F713E85C19ED`; final SHA-256
  `3DAB158FA1B73AC6A16F0E5D1D4A4821E38BF1269600222C3806B823CE64A644`.
- **Cumulative probe audit:** all 36 probes across Experiments 0266-0270 match Go exit
  status **36/36** and normalized stdout **24/36**. The 12 remaining text mismatches are:
  `neg22/single-object-five-missing`, `neg222/string-apparent-missing`, and the ten
  `negFinal` missing-set fixtures in the documented outer-chain shape. Audit SHA-256
  `7CAA67F9E4DE2D2100EDC53ECA48F69A5CC3FFDED3F289C58A38A10BE0E5D418`.
- **Frozen TypeNeg60:** **60/60 diagnostic-key exact**, 60 exit-status matches, zero skip and
  zero one-sided missing; normalized stdout remains **48/60** with the same four improvements
  and same 12 pre-existing message-only differences. Summary SHA-256
  `F1E2A32B9304FA38E04F964D2774883EF08EA0A77213440F8BE52A3A805D233D`.
- **Offline build:** single-node Release build with `-m:1 -nr:false` and
  `-p:UseSharedCompilation=false`: 0 warnings / 0 errors. Final Core DLL SHA-256
  `A5B0C8F4F3BD83A7D6352610B3780977F37E1E108F709F6F129F03ABF7055462`; CLI DLL SHA-256
  `962F91BC9D3BC5EE4B03839337F73A9F955CF6AC71B637A24A7BE047EB2AF5D2`.
- `git diff --check` passes. Experiments 0266-0269 are preserved; this record and the index
  append the follow-up evidence.

## Limits

Full serial xUnit, Native AOT, blind105, official949, R6 check/emit, and performance
measurements remain outside this constrained slice. The working tree remains uncommitted.
Remaining recorded risks are the old outer TS2322 chain on primitive-like intersection
missing diagnostics, non-string primitive-like wrapper properties not exhaustively probed in
the matrix, the old single-object five-missing formatter, and the 12 pre-existing TypeNeg
message-only differences.
