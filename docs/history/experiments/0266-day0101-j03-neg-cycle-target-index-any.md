# Experiment 0266: j03-neg TypeNeg 056 cyclic target property and index relation

> Integration provenance (2027-01-01): migrated from the `j03-neg` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0266. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), `j03-neg` independent working-tree slice.
- Status: **Accepted uncommitted working-tree candidate**. Frozen TypeNeg60 diagnostic-key
  exactness advances **59/60 -> 60/60**; only `056-cycle-target-index-any` changes diagnostic
  keys. Three adjacent TypeNeg cases also correct their rendered target type text, and eight
  new permanent Facts cover the original failure plus positive and negative neighbors.
- Provenance: base HEAD `8500b3e`; pinned `typescript-go` checkout at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; read-only frozen
  rc6-g2 baseline executable SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Scope: no commit, push, tag, release, version change, AOT publish, full xUnit run, network
  source, GPU use, or performance sample. All new inputs, candidates, outputs, audits, and
  test logs remain ignored under `artifacts/jan/neg/`.

## Root cause

During inference of the imported `useDict` object, resolving `Dict.kind: typeof useDict`
re-enters the active `Dict` member table. The reporting pass observes provisional member
tables. The relation shortcut for an empty object tested `.Properties.Count == 0` and the
other signature counts without checking whether those tables were provisional sentinels, so
it accepted `A & B` as assignable to unresolved `Dict`. The later pass could see the missing
member, but its diagnostic window had already closed. In addition, anonymous object display
printed named properties and omitted sibling index signatures, causing `{ required: string;
[key: string]: any }` to render as `{ required: string; }`.

The pinned checker exposes the declared member symbol table before resolving member types
(`internal/checker/checker.go` `resolveObjectTypeMembers`), and its anonymous type printer
emits index signatures before named properties (`internal/checker/nodebuilderimpl.go`
`createTypeNodesFromResolvedType`).

## Accepted changes

1. **Relation-only declared property shells during recursion** (`TypeResolver.cs`,
   `Symbols.cs`, `TsType.cs`). While an interface table is provisional, relation code can
   enumerate names, keys, and optionality from the active and merged declarations plus the
   already-resolved inherited provisional table. These shells are never cached as the real
   member table. If a source provides a shell's property, relation resolves the real property
   through `GetProperty` before comparing its type, so placeholder types cannot accept an
   incompatible member value.
2. **Provisional target properties and index signatures in intersection and object relation**
   (`TsType.cs`). Both `IsIntersectionAssignableToObject` and `IsObjectAssignableTo` consume
   provisional target properties and call `GetProvisionalIndexSignatures()` for target index
   checks. Missing required members are aggregated as TS2739/TS2740 when multiple are absent,
   while a single absence remains TS2741. Optional properties and satisfied explicit members
   remain valid.
3. **Resolved-only empty-object shortcut** (`TsType.cs`). The early "target has no members"
   success path now applies only when property, index, call, and construct tables are resolved
   and empty; a provisional sentinel is no longer treated as `{}`.
4. **Anonymous object display includes index signatures** (`TsType.cs`). Objects that have
   both named properties and index signatures render signatures before properties, matching
   the pinned printer. Index-only, callable-only, and signature-free displays retain their
   existing formatting.

## Rejected and superseded iterations

- **Fallback without guarding the empty-target shortcut (rejected).** The first candidate
  added provisional property/index retrieval only inside `IsIntersectionAssignableToObject`
  and `IsObjectAssignableTo`. The reporting pass still returned success from the earlier
  empty-target shortcut before those methods ran, so the original 056 Fact remained red.
  Excluding provisional sentinels from that shortcut was required; the rejected state was
  replaced in the same working tree and no rejected source delta remains.
- **Direct indexed-access probe annotations (rejected fixture form).** Initial controls wrote
  `x: A & B & { kind: Dict['kind'] }`, which made the probe itself circular under the oracle
  and introduced TS2502/TS7022. The permanent fixtures instead make the cyclic `kind` member
  optional and use an independent interface for the present-property controls.
- **Earlier shell plus assignment-gate relaxation (not repeated).** Experiment 0234 already
  recorded that relaxing `dependsOnProvisionalReturn` with property shells failed 056 and was
  reverted. This change keeps assignment timing intact and fixes the relation/display
  semantics at the recursion boundary.

## Evidence

- **Permanent regression tests:** eight new Facts in `PolymorphicThisCycleRegressionTests`:
  exact 056 diagnostics and string-index display; multiple missing required properties;
  incompatible present property type; optional/matching positive controls; numeric index
  negative control; single-object source; merged interface declaration; and non-cyclic
  anonymous property-plus-index display. Before the fix, the initial six Facts were red
  **1 pass / 5 fail** (only the valid positive control passed). Final class result:
  **33/33 PASS**, TRX SHA-256
  `1C2320583D20E402A55512E58102DD90A7998F8FABCD87B43334C897D88C5B6D`
  (`artifacts/jan/neg/runs/xunit/polymorphic-this-cycle.trx`).
- **Adjacent xUnit cohort:** TypeRelationsWave3, ObjectLiteralDiagnostics,
  HeldoutDiagnosticWidening, StringIndexSignatureError, IndexSignatureAnyRelation,
  MixedIndexSignatureRelation, NegativeD1231, TypeRepair, ObjectLiteralContextCertificate,
  ExploratoryV9TypeDiagnostics, LazyInterfaceMemberResolver, and VueVNodeMembers classes:
  **89/89 PASS**, zero skipped, TRX SHA-256
  `B52B899B5AEBDEE64E7A604BF1444EB52238C61200982F11AE1AAC568A1778CB`
  (`artifacts/jan/neg/runs/xunit/adjacent-relations.trx`).
- **Additional oracle probes:** eight isolated cyclic/display probes under
  `artifacts/jan/neg/probes/`; offline Release candidate matches fixed Go on stdout (LF
  normalized) and exit status **8/8**, audit SHA-256
  `6D723C3905E5A3F09A3B3C28C6A8A26153ED8DC51560A4F0AA96E4B29B996497`
  (`artifacts/jan/neg/audits/probe-comparison.json`). This includes the added single-object
  source and merged-declaration controls used by the final two Facts.
- **Offline build:** local no-source restore via ignored
  `artifacts/jan/neg/NuGet.offline.config`, then single-node Release build with
  `-m:1 -nr:false -p:UseSharedCompilation=false`: 0 warnings / 0 errors. Final Core DLL
  SHA-256 `AEBBF0907DD3F6BB663A48958DF8FBCA744C9997F3455B8478482B7417610AE0`; CLI DLL
  SHA-256 `73D88C1AF940AE9186F28A193EA2B74CA834A5C5BE7CF4540089DF5B4C7576B6`.
- **Frozen TypeNeg60:** read-only inputs and frozen rc6-g2 Go stdout, no skipped cases:
  **60 executed / 60 exit-status matches / 60 diagnostic-key exact**, one-sided missing 0.
  Only 056 changes expected diagnostic keys: `use-dict.ts(6,11) TS2741` now appears before the
  existing line 7 and line 8 diagnostics; its full rendered text matches Go. Relative to the
  frozen rc6-g2 candidate, normalized stdout text matches for **48/60** (up from **44/60**):
  004, 007, 047, and 056 all move to Go-identical text. The remaining 12 message-only
  differences (015, 016, 023-028, 033, 038, 046, 049) are unchanged from the frozen baseline.
  Raw-byte stdout equality is 5/60 because the managed CLI emits CRLF while frozen Go stdout
  uses LF; no claim uses raw-byte equality for TypeNeg scoring. Summary SHA-256
  `99EF92853662C22E95F9A643ADEE73F4D114BAF5A2CF1FB1039764BEC73F31C1`
  (`artifacts/jan/neg/runs/type-neg-cli-01/summary.json`).
- `git diff --check` passes. Modified tracked paths are limited to `TsType.cs`, `Symbols.cs`,
  `TypeResolver.cs`, `PolymorphicThisCycleRegressionTests.cs`, this record, and the history
  index.

## Limits

The full serial xUnit suite, Native AOT publish, blind105, official949, R6 check/emit, and
performance measurements were not run in this slice by task constraint. The candidate
remains uncommitted. The 12 pre-existing TypeNeg message-only differences remain outside
this task; no broad relation-cache, assignment-ordering, or diagnostic-suppression change is
claimed.
