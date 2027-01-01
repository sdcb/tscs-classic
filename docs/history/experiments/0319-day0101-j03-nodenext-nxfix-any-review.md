# Experiment 0319: day0101 j03-nodenext nxfix any semantics review
> Integration provenance (2027-01-01): migrated from `j03-nodenext` uncommitted final change; originally Experiment 0265 on that branch, renumbered to 0319. Combined integration is Experiment 0329.


Date: 2027-01-01 (Asia/Shanghai)

## Independent verification

The j03-nxaudit 42-case report was independently reproduced under
artifacts/jan/nxfix/scripts/run-matrix.ps1 with fixed Go 89d5d5b, frozen rc6, and the final
nxFinal candidate (Core DLL F6A1B110...F09FE10). Every process ran in a 2 GiB Windows Job
with a 15 s timeout and 64 KiB capped output reads.

Pre-fix results matched the audit: canonical candidate-vs-Go 25/42, rc6-vs-Go 11/42,
candidate-vs-rc6 17/42, one new whole-case regression (39-any-call-minimal), 15 improvements,
and introduced false-positive diagnostics at 33-any-export, 36-enum-export, and
39-any-call-minimal. The minimal any case had Go exit 0 and rc6 exit 0, while nxFinal exited
2 with TS2349 on { default: any }.

## Accepted correction

Root cause was the local synthetic-default trigger calling TryGetPropertyType(any, "default")
and treating top-level any as having a default member. The accepted minimal change excludes
PrimitiveType { IsAny: true } from that trigger; CJS export = any namespace imports return
the original any type, preserving calls, new, arbitrary properties, and all assignments.

The fix is deliberately local to the namespace wrapper condition:

- It does not change TryGetPropertyType globally.
- ESM-to-CJS namespace imports still enter the existing isEsmCjsRef branch and retain Go's
  { default: any } wrapper. Focused ESM cases verify TS2349/TS2339/TS2322 remain.
- import = require, typeof import, default imports, unknown, and unresolved error-type
  controls keep their previous behavior.

## Final verification

Focused 10-case any matrix improved from 7/10 to 9/10 canonical Go exact with zero new
regressions and five improvements. The original minimal case and full CJS any case now match
Go exactly. Independent 42-case audit improved to:

- canonical candidate-vs-Go 27/42;
- trailing-adjusted 20/42 and raw byte exact 3/42;
- new whole-case regressions relative to rc6: 0;
- improvements: 16;
- candidate-vs-rc6 canonical 18/42;
- introduced false-positive diagnostics remaining: 1 (pre-existing 36-enum-export TS2503
  coordinate drift); the two any-root diagnostics are gone;
- timeouts 0, truncated streams 0, all 199 input files unchanged.

Permanent regression coverage expanded from 15 to 18 Facts. New Facts cover full CJS any
namespace semantics, any through import = require / typeof import / default import, the ESM
{ default: any } negative path, and unknown / missing-name controls.

- Regression class: 18/18 passed.
- Targeted module/relation cohort: 199/199 passed.
- Additional module/export/namespace cohort: 32/32 passed.

TRX files are under artifacts/jan/nxfix/evidence/trx/. Final Core DLL SHA-256 is
D0730B92430C636BEEC31A69276783A3B41A5A641F2298738B2E62A6347E2DB5; apphost stub remains
F324F558...C60DA0. Evidence:

- artifacts/jan/nxfix/REPORT.md
- artifacts/jan/nxfix/evidence/binding.json
- artifacts/jan/nxfix/evidence/anyfix-final/results.json
- artifacts/jan/nxfix/evidence/audit42-final/results.json

## Rejected experiments and residual limits

- **Returning any unconditionally for namespace imports** was rejected: fixed Go wraps ESM
  namespace imports of CJS export = any as { default: any }, while CJS imports remain any.
  The accepted condition keeps both contexts exact.
- **Changing TryGetPropertyType(any, ...) globally** was rejected to avoid affecting ordinary
  any property reads outside the export = wrapper gate.
- **Fixing ESM-wrapper constructor diagnostics or enum-coordinate drift** was not attempted.
  The 10-case any matrix still misses Go's TS2351 on new ns() for the ESM wrapper, and the
  42-case audit still has one enum TS2503 drift; both are pre-existing rc6/frozen-boundary
  mismatches, not regressions introduced here.
- No commit, push, AOT publish, full xUnit run, full historical conformance gate, or
  performance sample was run. Frozen blind105, official949, TypeNeg, Vue/Hono, and 1,104
  artifact totals are not claimed as updated.
