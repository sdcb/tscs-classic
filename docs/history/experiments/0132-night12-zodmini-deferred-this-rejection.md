# Experiment 0132: night12 zodMini deferred `this` binding rejection

Date: 2026-12-31 (Asia/Shanghai), night 1231 / zodMini

- Night12 migration: source zodMini rejection record renumbered from 0121 to 0132; original diagnostic patch and evidence remain read-only under `../n31-zodFix/artifacts/night/zodMini/`; rejection retained, no source change integrated; combined acceptance is Experiment 0134.
- Status: **Rejected; no source change integrated.** The experimental working-tree
  patch was preserved and the three tracked semantic source files were restored to
  commit `1dc4dfaec2148e9cb64913efd55a38adb1d72c05` with `apply_patch`.
- Independent evidence root: `artifacts/night/zodMini/` with tool outputs, Go
  baselines, run summaries, and the original patch backup kept separate.
- Preserved original patch (contains the temporary `TSCS_ZOD_TRACE` diagnostics):
  `artifacts/night/zodMini/backup/original-working-tree.patch`, SHA-256
  `B1D84A2390A08D88F26F9D3180F2AAB9B998464DA19C67891D455697E81E4524`.
- Fixed oracle verified read-only: `typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Builds were single-node `dotnet build src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release --no-restore -m:1 -nr:false`
  with 0 warnings/0 errors (experimental tree and restored HEAD). No full xUnit,
  network access, commit, push, or version/deployment changes were performed.

## Hypothesis tested

The interrupted experiment replaced eager inherited-member `TypeRelations.SubstituteThis`
with a cached deferred `PolymorphicThisBoundType`, made selected conditional branches
lazy, added canonical interface/class instantiation identities, and instrumented Zod
binding diagnostics. It was tested against one minimal repro first, then real Zod v4
and `this` probes. Every bounded run attached a Job Object with
`jobMemoryLimitMiB = 1536` (`1610612736` bytes) and `processMemoryLimitMiB = 1536`.

## Evidence

All summaries are under `artifacts/night/zodMini/runs/`; candidate stdout/results are
under `artifacts/night/zodMini/outputs/current/` and Go baselines under
`artifacts/night/zodMini/baseline/go/` (input digests remained unchanged).

| Probe | Experimental patch | Restored HEAD `1dc4dfa…` | Fixed Go `89d5d5b…` |
| --- | --- | --- | --- |
| Minimal `v4-zodtype-nongeneric` (15 s) | exit 2, 5.558 s, 2 diagnostics, 113,168,384 B peak process | exit 2, 6.614 s, 2 diagnostics | exit 2, 0.154 s, 2 diagnostics |
| Real Zod v4 `classic/schemas.ts` (40 s) | exit 2, 13.685 s, 44 diagnostics, 621,768,704 B peak process | `System.OutOfMemoryException` at 22.891 s (raw exit `-532462766`, peak process 1,233,829,888 B) | exit 2, 0.250 s, 2 diagnostics |
| `this-in-conditional-variance` | exit 2, 0.445 s, 2 errors TS2526 `(15,32)` and `(16,32)` | exit 2, 0.428 s, same 2 TS2526 errors | exit 0, 0 diagnostics |
| Basic `interface-this-standard` | exit 0, 0 diagnostics | exit 0, 0 diagnostics | exit 0, 0 diagnostics |

Details and findings:

- The minimal case does not require the experimental source change: clean HEAD already
  completes within 15 s and the 1.5 GiB Job limit. Both candidate trees match the Go
  diagnostics after newline normalization (tscs emits CRLF; Go emits LF). The earlier
  4 s timeout was too short for this probe; the 15 s retest summary was therefore not
  evidence that deferred binding fixed a hang.
- Deferred binding does avoid the out-of-memory failure on real Zod v4
  `classic/schemas.ts`, but it does not preserve diagnostic parity: 44 diagnostics vs
  2 from Go. It introduces/retains false positives including TS2526 at
  `schemas.ts(42,38)` and `(43,38)` and cascading TS2345 errors around `ZodType`/`this`.
- The focused `this` counterexample still reports two TS2526 errors: `this` inside the
  nested conditional parameter type is not bound to the receiver. Since both the
  experimental tree and clean HEAD reproduce those two errors, the hypothesis also does
  not resolve this pre-existing counterexample.
- Basic inherited `this` (`interface-this-standard`) passes on both trees, so the
  rejection is specifically about nested conditional `this` preservation and real-Zod
  diagnostic parity, not the simple rebinding path.

## Disposition

Reject the deferred-binding experiment as formulated. The original patch is retained
for provenance, and the semantic source tree is clean at the starting commit. A future
attempt must preserve receiver binding through nested conditional types and match Go
diagnostics on real Zod before this approach is reconsidered.
