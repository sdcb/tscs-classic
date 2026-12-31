# Experiment 0173: day1231 negBday merged-interface generic identity review fix

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / `negBday` follow-up on the
  uncommitted `d31-negativeD` slice.
- Migration note: migrated from the read-only sibling stage originally recorded as Experiment
  0156; renumbered here as 0173 to avoid colliding with existing anchor history. The 0172
  reference below corresponds to that original 0155 base record; sibling evidence paths remain
  provenance and are not rewritten.
- Status: **Accepted local review fix** — confirms the independent review's TS2717
  false-negative counterexample against the parent candidate, narrows the generic identity
  fast path, and preserves all prior gains. No subagent, goal, cross-thread message, network,
  cleanup/deletion, push, release, tag, version or deployment change; no full xUnit run at the
  sibling stage and no performance claim.
- Provenance: clean base `315cf4e` plus the working-tree changes from Experiment 0172 and
  this fix. Fixed Go oracle `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, shared `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Confirmed review counterexample and contract

- Parent candidate Core SHA-256
  `3968076357973E9BCEAFBEE1553E41EB9F03DD6A535B91F0BFF63D4835E5BA46` accepted the
  review input with exit 0. Fixed Go reported TS2717 at the second `x`, line 4 column 15:
  `Property 'x' must be of type 'Box<string>', but here has type 'Box<string>'.`
- Root cause: `TypeRelations.CompareStructuralIdentityCore` treated any two named generic
  objects with the same base display name and identical arguments as identical without
  checking their generic declaration targets. Pinned Go
  `internal/checker/relater.go` `structuredTypeRelatedToWorker` only takes that reference
  argument fast path when `source.Target() == target.Target()`; distinct declarations fall
  through to structural identity.
- Additional fixed-Go probes established both sides of the contract: different members in
  `A.Box<T>` and `B.Box<T>` report TS2717; structurally identical members in two distinct
  generic declarations remain compatible; same declaration/same arguments remains
  compatible; same declaration/different arguments reports TS2717; non-generic same-shape
  declarations remain compatible. The fix therefore requires the same non-null
  `GenericSymbol` for the fast path and uses structural identity otherwise, rather than
  rejecting all cross-declaration generic identities.

## Change and regressions

- `TsType.cs` adds the same-generic-symbol guard with pinned-Go provenance comment.
- `NegativeD1231RegressionTests.cs` adds two Facts: the reviewer's different-member
  counterexample must report exact TS2717, and the structurally identical-member control
  must remain diagnostic-free. The original four negative-regression Facts are retained.
- Targeted tests: new class **6/6** PASS; expanded adjacent index-signature/interface-merge/
  heritage cohort **57/57** PASS. Original TypeNeg 60-case comparison remains **49/60** for
  both parent and fixed candidates, with **0** changed cases and **0** exact regressions.
- Independent identity probes: **5/5** fixed candidate cases match fixed Go exactly. The
  parent candidate differed only on the confirmed different-member counterexample.

## Evidence

- Evidence root `artifacts/night/negBday/` separates frozen inputs, parent baseline,
  candidate outputs, build, targeted tests, AOT, r6 and audits. Input manifest SHA-256
  `5C46F00B497E333DA015BB1026C5D85A4E000B83692623BE0D8AB54D0D5316CF` covers 60 TypeNeg
  cases plus five identity probes.
- Identity probe comparison `comparisons/probes.json` SHA-256
  `0F5D57F6F845C187A6C4F30293F0750529A48966C3F08C3C0D85BDC19C298B08`.
- Parent TypeNeg summary SHA-256
  `3FDEBFD6784DAF0D81151985140EDD6477ACDF5B02713CC8D266AE470CBF6F30` (49/60); fixed
  candidate summary SHA-256
  `9BD976BD5E6DB4A2E048E6EF1B596498B170380D3F87A5A5880E19029E6234EB` (49/60).
  Comparison SHA-256
  `2B8503FAE2F1C2ED495FAC8C37FB5F3BAD8833A13CAA3340684DD4BED46F83F8`,
  gate SHA-256 `2670857B5FE2A3D1FFA114032FDCB388F60FABDDDFAD01CB4AA5F97C1DE54733`.
- Fixed candidate Core SHA-256
  `0EC145AA4E365707496AA592AE2ED493DB009DFE140A0DA15BFC86B1A3564C02`; targeted
  class log SHA-256 `6C76EE87454CD8351287D53C57C4EECF9F6F30B29E4429A15AA07F7A48865EDC`;
  adjacent cohort log SHA-256
  `C8D6636AE617D4ED0FF4ED1CB67BC4006D520A8BEE0F4949B1133CEC1A83A8CF`.
- AOT candidate `aot/publish/win-x64-aot-aot/tscs.exe`, 19,874,816 bytes, SHA-256
  `59A508CCE8972B6A16940D9475E350B84FEC279E5DF1DB2699766FCCB055382D`.
- r6 check/emit vs parent candidate: Vue 42, Hono 45, routing-controllers 0,
  ts-essentials 0 in both variants; added/changed/removed diagnostics all 0. Comparison
  SHA-256 `0B90AFD1F5557B9FEF6ED4E08F95328A5DB38BA69A59B9B6C9A6E62650D142A2`.
- r6 direct-Go artifact audit SHA-256
  `FED9D60B87BA30498145AF0E71A52587D07D4965BBDE53933AF65BB21F0931D5`: **922/922**
  artifacts match Go, 0 missing/extra, 0 changed from parent, 0 regressions.
- Parent evidence under `artifacts/night/negativeD/` was read only and left unchanged;
  all new outputs and counterexample evidence are under `artifacts/night/negBday/`.
