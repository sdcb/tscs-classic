# Experiment 0069: int10 memFix retention, delivery docs and memProbe history integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting and adjacent baseline: `472914c9ca1d47118a91fb197e9f84b27597252e` (int9 final,
  Experiment 0067), full-gate evidence `artifacts/day/int9/runs/round-int9-r2`, AOT SHA-256
  `D7DE61C28BA38EF84AE0411848952FE43870AC724C5275F5C3D898597CB6BC4E`.
- Pins verified read-only: `../typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only inputs: `../tscs-day-memfix-1230` memFix source, retention test and history;
  `../tscs-day-deliverydocs-1230` guide/README delivery docs; `../tscs-day-memprobe-1230`
  diagnostic history. No sibling file or evidence was modified.
- Status: **Accepted after full serial gate**. No push, release, version change, deployment
  change, network access, formal performance claim or historical-evidence rewrite was made.

## Integration

- `38fdc6d` migrates `SemanticProgramContext.cs` and the new
  `SemanticProgramContextRetentionTests.cs` byte-identically to the memFix candidate
  (SHA-256 `51B2E5AE…B88036` and `6B92DEC4…691D1`).
- `b73aaf2` migrates `README.md`, `tools/LspScenarios/README.md`,
  `tools/LspWarmLab/README.md` and the new `docs/developer-guide.md`. All four files are
  SHA-256 identical to the deliveryDocs candidate; relative Markdown links resolve within this
  tree and the guide describes the actual default/opt-in Watch, LSP, observer, scenario and
  WarmLab entry points without changing product behavior.
- `5f1e2c9` preserves memProbe as this tree's diagnostic-history
  [Experiment 0068](0068-memprobe-warmbase-cwt-retention.md). Its Product base
  `bc8bc58`, six GC checkpoints, heap-dump root chain and minimal CWT counterexample remain
  historical; evidence stays read-only under the diagnostic sibling's
  `artifacts/day/memProbe/` and is referenced rather than copied.

## Root cause and fix

memProbe established true managed-root retention in a 100+3 single-PID WarmLab run: post-GC live
heap grew from 6.978 MiB / 74,672 objects to 53.019 MiB / 712,619 objects, with
`SemanticProgramContext` 79→1,034 and `Checker`/`DiagnosticBag`/`SourceModule` 158→2,068.
`retire2` does not apply because WarmLab keeps four documents open (`didClose=0`).

`SemanticProgramContext` used `ConditionalWeakTable` for
`_declarationTypeResolvers` (`TypeSyntax -> TypeResolver`) and
`_declaringClassByMember` (`SyntaxNode -> ClassSymbol`). `SourceSyntaxCache` reuses syntax
across generations; a live syntax key kept a value alive whose resolver/symbol graph reached
back through `Checker` to the table owner. Every retired compilation graph was therefore
self-rooted.

The fix makes both maps context-owned reference-identity `ConcurrentDictionary` instances.
They live and die with their `SemanticProgramContext`; shared syntax in a later generation no
longer reaches a retired context. Registration remains last-writer-wins with concurrent reads,
and program isolation, weak optional-property/generic-variance caches, cancellation, range
sync, local reuse and all other semantic behavior are unchanged.

## Verification

- Offline single-node Release restore/build of the test project: 0 warnings / 0 errors;
  combined retention, isolation, cancellation, query, LSP protocol/incremental/snapshot and
  lifecycle targeted cohort `runs/memfix-targeted`: **80/80**, including the new 24-generation
  forced-GC test (TRX SHA-256 `0DA68490D227A13ADB0A486909E4C99A917889CDEE94AD51446ED24B6511835B`).
- Final complete `round-int10` against int9 `round-int9-r2` exited **0**:
  - serial full xUnit **4,303/4,303**, TRX SHA-256
    `CB7181909F63CF011FD81FA39972A9AA037005992110FDF7E3128BAEABA7DC6E`;
    IncrementalTargeted **56/56**, TRX `D51A66D5…9FDE90`.
  - AOT `publish/win-x64-aot-round-int10/tscs.exe`: SHA-256
    `E63C5CECBB30B6EB7648F8ABE1B8F7E266D9862B3075EE7C5B5CBF56429A7E70`,
    17,888,256 B, Version 0.4.0.
  - frozen 105: 61 pass / 28 fail / 16 skip, 105/105 full projections identical to int9;
    official 949: 749 pass / 70 fail / 130 skip, 949/949 identical, 944 stdout exact Go.
  - r6: Vue 53 / Hono 67 / routing-controllers 0 / ts-essentials 0; v3
    `noNewRegressions=true`, direct-Go **922/922** byte-identical (461 JS + 461 maps),
    0 changed/regressed versus int9.
  - TypeNeg: 45/60 Go-exact and 60/60 int9-exact, 0 added/removed; probes
    9/9 + 3/3 + 6/6; LSP and Watch host smokes PASS; all independent audit gates true.
- Final-code observer reruns under `artifacts/day/int10/observer/`:
  - `semantic-existing-320`: 6 scenarios / 345 generations / **2,787/2,787** assertions
    (skip 1,015, checked 2,814, fallbacks 170).
  - `semantic-local-320`: 7 scenarios / 351 generations / **2,842/2,842** assertions
    (skip 2,624, checked 1,900, fallbacks 104).
- WarmLab self-test **11/11**; final `--incremental-local` 3+1 functional run
  `int10-warmlab-3p1-local` **PASS** on one process per server: tscs PID 31100, Go PID 9908,
  4/4 rounds and health checks each, 4 opens, 40 range-sync `didChange`, 0 `didClose`,
  0 critical / 38 informational differences, 0 server errors/timeouts, timeout guard PASS.
  Both advertise syncKind 2; tscs remains push (86/0) versus Go pull (2/86).

## GC evidence reference

WarmLab's post-timing `dotnet-gcdump` probe succeeded (exit 0) on the final binary. Its
`heapstat.txt` records **3,159,113 GC heap bytes / 19,352 objects**. The report contains no live
`TypeScriptCS.Semantic.SemanticProgramContext`, `TypeScriptCS.Semantic.Checker` or
`TypeScriptCS.Diagnostics.DiagnosticBag` rows; bounded active state is visible as
`ProjectSession=2`, `SemanticIncrementalGeneration=2`, `SourceFileSyntax=4`. This is
functional boundedness evidence for the retention fix, not a 100-round performance sample.

- `artifacts/day/int10/warmLab/outputs/int10-warmlab-3p1-local/summary.json`
  (SHA-256 `3D26995761DA481BD3C8F11C7C9859B27B4109890BBD20D60ADC88EEB994A6FD`)
- `artifacts/day/int10/warmLab/outputs/int10-warmlab-3p1-local/tscs/gc/heapstat.txt`
- `artifacts/day/int10/warmLab/outputs/int10-warmlab-3p1-local/tscs/gc/tscs-31100.gcdump`
  (642,706 B, SHA-256 `06E7E3B3FDE427CB0696FF47A8C15D46B582DA856DDEB8E2C636511C4E2811CF`)
- Historical baseline attribution: sibling read-only
  `../tscs-day-memprobe-1230/artifacts/day/memProbe/report.md` and
  `../tscs-day-memfix-1230/artifacts/day/memFix/outputs/`.

## Evidence layout and boundaries

`artifacts/day/int10/` keeps `inputs/` (copied frozen orchestration fixtures), `baseline/`
(pins and sibling SHA-256 comparisons), `runs/` (targeted builds/tests, `round-int10`, logs),
`observer/` and `warmLab/{inputs,baselines,outputs}/` separated. `git diff --check
472914c..HEAD` and the worktree are clean after the final docs commit.

Default LSP remains Full; `--incremental` and `--incremental-local` use range sync. Local
reuse remains experimental, default-off and fail-closed. Existing 105/949/r6 residuals above
are inherited unchanged from int9. Windows was exercised; offline Linux CI and WarmLab
`/proc` fallback were not run here. The 3+1 GC snapshot is not a performance claim.
