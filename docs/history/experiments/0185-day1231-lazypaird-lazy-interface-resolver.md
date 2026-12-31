# Experiment 0185: day1231 lazyPairD lazy interface member resolver migration

Date: 2026-12-31 (Asia/Shanghai), day1231 / lazyPairD
- Migration note: migrated from read-only sibling `d31-lazyPairD`; renumbered 0175→0185 and upstream references 0169/0170→0183/0184. Product and tests were frozen before migration, and only the accepted lazy interface-member resolver is taken.

- Status: **Accepted independent candidate; uncommitted for integration.** Based on clean
  day6 HEAD `e49f2c7178dedde2ae0302016d8abb90b5111f9b`, this tree migrates only the lazy
  interface member resolver accepted by read-only sibling Experiment 0184. The rejected
  Experiment 0183 direct hash-key candidate was not migrated; instantiation key structure,
  canonical string keys and `TypeAliasLinks.Instantiations` are unchanged.
- Provenance: pinned `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Candidate binaries:
  `tscs.exe` `F2DD043D37E103320291B8A30C9AD0C87AB50B6567F87094AAF6FBDDCA3F621E`,
  `tscs.dll` `C30CBA696974395D9D2112966592B3E3B92741ACC09C95D8580162E4F1579579`,
  `TypeScriptCS.Core.dll` `85BE3EEF8BE1AEBCCDAAA9173E8298BC19F4FD420BB77A3F7ECA2C8BF79BBEC7`.
  Evidence is isolated under `artifacts/night/lazyPairD/`, with frozen inputs, Go baselines,
  candidate outputs and run audits in separate subdirectories.

## Migrated source

- Added `src/TypeScriptCS.Core/Semantic/IObjectMemberResolver.cs` (444 B) with the seven
  interface member views: properties, index, call and construct signatures, base types,
  declared-members flag and polymorphic-this flag.
- `ObjectType` now stores one lazy owner/resolver slot. An instantiated interface starts with
  its `InterfaceSymbol` owner, materializes one `InterfaceObjectMemberResolver` on first
  member access, and shares the existing thread-static reentrancy guard across all member
  tables. Recursive lookups still return the non-cacheable provisional sentinel; successful
  access caches the materialized table, and exceptions unwind through `finally`.
- `InterfaceSymbol.CreateObjectType` no longer allocates a closure plus seven delegates per
  instantiation. Its lazy resolver caches the resolved merged member table and polymorphic
  `this` binding, preserving the existing resolution, merging, provisional and active-binding
  behavior. Day6 enum and negative-diagnostic source remains unchanged; a direct comparison
  against the accepted sibling shows differences only in those unrelated day6 sections.

## Permanent regression coverage

Added `tests/TypeScriptCS.Tests/LazyInterfaceMemberResolverRegressionTests.cs` with five
Facts, all active in the ordinary test project:

1. Recursive generic first access transitions from owner to resolver, resolves all member
   tables, preserves the self-reference and caches table identity.
2. Inherited generic first access includes base members, base types and the polymorphic
   `this` constraint while lazily resolving the base instance.
3. Negative inherited/generic diagnostics remain TS2322 for a wrong member type and TS2741
   for a missing derived property.
4. Cancellation recovery: a real interface resolver wrapped to throw the supplied
   `OperationCanceledException` on first `Properties` access leaves no poisoned cache or
   thread-static guard; retry resolves and caches the real members.
5. Four dedicated workers, each owning an independent `Checker` and type graph, meet a
   barrier before concurrent first access. This exercises the supported threading contract;
   concurrent mutation of one shared `ObjectType` remains outside that contract.

The new Facts passed **5/5**. The existing 18-class interface/inheritance/polymorphic-this/
parallel/thread-static/Zod semantic cohort plus the new class passed **132/132**, with 0
failed and 0 skipped (`runs/xunit/interface-lazy-final.trx`, SHA-256
`5F7A3E8949C1F5E7BB8F793C6001110995378AD737326EA855EB73E6542BCD08`). No new product
regression was observed, so the candidate is not HOLD.

## Bounded Zod 6 verification

Six real Zod cases were run serially with both a 1536 MiB process limit and a 1536 MiB
Windows Job Object limit plus a 40 s timeout. Fixed Go baselines were generated into
`baseline/go-r2/` and candidate outputs into `outputs/candidate/r2/`; both read the same
frozen `inputs/` trees and neither changed an input file.

| Case | Files / bytes | Go exit/diag | Candidate exit/diag | Normalized stdout | Elapsed ms | Peak Job bytes |
| --- | --- | --- | --- | --- | ---: | ---: |
| `v4-classic-outer` | 90 / 856,776 | 2 / 2 | 2 / 2 | exact | 21,299.004 | 1,206,329,344 |
| `classic-plus-coerce` | 90 / 856,831 | 2 / 2 | 2 / 2 | exact | 21,698.133 | 1,188,839,424 |
| `classic-plus-coerce-types-only` | 91 / 857,134 | 2 / 2 | 2 / 2 | exact | 20,623.078 | 1,156,235,264 |
| `classic-plus-coerce-string` | 91 / 857,194 | 2 / 2 | 2 / 2 | exact | 19,808.467 | 1,142,472,704 |
| `classic-plus-coerce-number` | 91 / 857,210 | 2 / 2 | 2 / 2 | exact | 23,872.252 | 1,160,937,472 |
| `classic-plus-compat` | 90 / 856,831 | 2 / 2 | 2 / 2 | exact | 31,962.056 | 1,147,121,664 |

All six matched exit code, diagnostic count, empty stderr and LF-normalized stdout exactly,
with `jobAttachSucceeded=true` and input digest unchanged (`runs/zod6-r2-summary.json`,
SHA-256 `471357E365141F200AD93EA93355496267584EEB60C8AB01AC5DC51F4D855184`). The first
Zod harness attempt stopped during the first case's summary serialization because of a
PowerShell ordered-dictionary measurement error; its partial evidence remains untouched
under `baseline/go/` and `outputs/candidate/final/`. The corrected script used fresh `r2`
paths. Timings and peaks are evidence observations only; no performance claim is made.

## R6 check/emit and 922-byte comparison

R6 ran serial fixed-Go and candidate comparisons through the repository's frozen R6 protocol
with fresh output roots, without rebuilding inside the runner. Check and emit produced the
day6 expected candidate diagnostic counts: Vue **41**, Hono **40**, routing-controllers **0**,
ts-essentials **0** (fixed Go reported 0 for all four). Vue and Hono remain the known
mainline Go-diagnostic residuals; no new or removed R6 diagnostic occurred.

All four emit projects completed within their resource limits and produced **922/922**
artifacts (**461 JS + 461 maps**: Vue 248, Hono 314, routing-controllers 214,
ts-essentials 146). Independent SHA-256 and byte comparison found every candidate artifact
identical to the fresh direct-Go oracle output and to the read-only night14 artifact
baseline (`runs/r6-audit.json`, SHA-256
`535A229188DCD75354F4CBD5C1359CD66BA0623B7E236AAFDAC6048B88FA9C7E`, `allGood=true`).

## Rejected/remaining

- Rejected/not migrated: Experiment 0183's 128-bit hash-key equality and public
  instantiation dictionary key-type change. No key representation, oracle, test expectation,
  version, tag or deployment configuration was changed.
- Remaining: source and tests are uncommitted for integration; only the targeted cohort,
  six bounded Zod cases and R6 gates above were run. No full xUnit, full conformance suite,
  performance sample, network access, subagent, goal, cross-thread message, commit, push,
  release or cleanup of prior evidence was performed. Historical R6 Vue/Hono diagnostic
  residuals remain outside this lazy interface resolver change.
