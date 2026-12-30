# Experiment 0090: vueMore array conditional spread contextual typing

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night4

- Status: **Accepted diagnostic candidate; integrated into n31-integrate as `7e82a09`.** This is the night4 renumbering of read-only source vueMore Experiment 0082 (renumbered to avoid collision with nights 1–3). The source record below is preserved intact, including its historical uncommitted status.
- Source provenance: `../n31-vueMore/docs/history/experiments/0082-vuemore-array-conditional-spread-context.md` and read-only source evidence under `../n31-vueMore/artifacts/night/vueMore/` (not modified).
- Night3-relative integration: applied on top of night3 `c771659` (Vue 45 / Hono 53); `Checker.Helpers.cs` replaces recursive property-value widening with the existing shallow `WidenMutableLiteralType` plus pinned-Go provenance; `VueArrayConditionalSpreadRegressionTests.cs` is byte-identical to source (SHA-256 `9F1D97847CCFFFDB13BFB418F402EFDDE63ADC52704E89AAAEFCF82B91D812DF`) with two Facts.
- Independent night4 targeted verification: offline single-node Release build 0 warnings / 0 errors; `VueArrayConditionalSpreadRegressionTests` **2/2** TRX `artifacts/night/night4/runs/targeted-vueMore/trx/vueMore-targeted.trx` SHA-256 `26D2336F568DF681228109BE4EEEC35E4DE1C5F4A8DBB4AD7CC11EA95599FA6F`. Combined short-path `runs/r4` gate against night3 `runs/r3` is recorded in Experiment 0095; expected Vue 45→42 / Hono 53.
- Boundaries: the `Object.freeze([])` residual and rejected AOT publish history remain only in the source record below; development probes make no formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Status: accepted diagnostic candidate on uncommitted `night/n31-vueMore` from
  `0f25abb`; no commit, push, release, version, deployment, network, cleanup, or
  modification of existing evidence.
- Fixed pins: Go checkout `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Shared r6 inputs were read only from the main-tree absolute paths
  `C:/Users/sdfly/source/repos/tscs/artifacts/real-projects/runs/20261225-r6/check/5c79f6d61f1e44599ad36da6d81f4ade`
  and
  `C:/Users/sdfly/source/repos/tscs/artifacts/real-projects/runs/20261225-r6/emit/d89b7bef384e48e1a4e83a3d365bed8b`,
  then materialized without `out/` under `artifacts/night/vueMore/inputs/r6/`.

## Scope and change

The remaining Vue diagnostics at `compiler-core/src/parser.ts:999` and
`compiler-core/src/utils.ts:172` / `:208` shared the shape
`plugins: plugins ? [...plugins, 'typescript'] : ['typescript']` in an object
literal property. `CheckObjectLiteralWithContext` post-widened a non-array,
non-object property expression with recursive `WidenType(valueResult.Type)`,
which widened the contextually checked array branches' literal elements from
`'typescript'` to `string`. The pinned Go `checkExpressionForMutableLocation` /
`getWidenedLiteralLikeTypeForContextualType` widens only a fresh literal at that
expression, leaving already checked conditional array/tuple elements intact.

`Checker.Helpers.cs` now calls the existing shallow
`WidenMutableLiteralType(valueResult.Type)` in that branch and carries the Go
provenance comment. `VueArrayConditionalSpreadRegressionTests.cs` adds two Facts:
the optional object-property plus call-argument positive matrix
(`[...plugins, 'typescript']` and the non-spread conditional), and a negative
case that still rejects `'not-a-plugin'` with TS2322. Logical-falsy extraction
and predicate-overload work were intentionally left untouched.

## Minimal probes

`artifacts/night/vueMore/outputs/probes/array-conditional-spread/probe-audit.json`
records line:column:code outcomes against the pinned Go oracle, read-only managed
`9e032c3` baseline, and AOT candidate:

| Case | Go | `9e032c3` | AOT r4 | Result |
| --- | ---: | ---: | ---: | --- |
| `positive` | 0 | 2 | 0 | Go-exact; contextual spread/literal fixed |
| `isolation` | 0 | 3 | 0 | Go-exact; variable vs property isolation confirmed |
| `negative` | 4 | 4 | 4 | same positions/codes; invalid literals still rejected |
| `general-empty-array` | 1 | 2 | 2 | retained residual at `Object.freeze([])` branch |

## Targeted and AOT gates

- Offline single-node `-m:1 -nr:false` Release builds of CLI and test project:
  0 warnings / 0 errors. Targeted xUnit cohort including the two new Facts:
  **100 / 100**, TRX SHA-256
  `2F2B2C6FD9A4D0EA0939D74BB2D12832A6EBD542F662FA1AE2417C30BE00A828`.
  No full xUnit run was performed.
- Rejected AOT attempts were retained: `outputs/publish/win-x64-aot/` contains
  the managed self-contained publish produced before restoring with
  `PublishAot=true` (36 files, no native `tscs.exe`);
  `outputs/publish/win-x64-aot-r2/` and `win-x64-aot-r3/` are the failed
  ILCompiler publishes (`link` not found, MSB3073 exit 9009). Publishing to
  `outputs/publish/win-x64-aot-r4/` after adding local MSVC 14.52 and Windows SDK
  10.0.26100 `PATH`/`LIB`/`INCLUDE` produced `tscs.exe`, 17,904,128 B,
  `Version 0.4.0`, SHA-256
  `7BCC41A72F94E758D586459D6A907EA8A814C0115833C21F285AA7B45AC20B93`.
- Four-project AOT check and emit diagnostics against managed `9e032c3`: Vue
  **48 → 45** with exactly three removed TS2322 at
  `parser.ts|999|9`, `utils.ts|172|13`, and `utils.ts|208|13`; Hono stays **60**,
  routing-controllers **0**, ts-essentials **0**; 0 added / 0 changed in both
  variants. Audits:
  `outputs/r6/diagnostic-audit.json` SHA-256
  `6975F7E5B94692B016B8EE3AE267909A95AEF7CACC145EC72C3E7712D4AF434B` and
  `outputs/r6/emit-diagnostic-audit.json` SHA-256
  `6C55C93D82B9601D0A3F56FC02C022E6E09B84774179B3714153D566D8348D47`.
- Direct-Go emit audit: **922 / 922** byte-identical artifacts (461 JS + 461
  maps: 146 ts-essentials, 214 routing-controllers, 314 Hono, 248 Vue), 0 missing
  / 0 extra / 0 changed; `outputs/r6/emit-artifact-audit.json` SHA-256
  `D49F49250F2DEA4984EB05D81AA8F65C87290B193D197214C03D6A299B7EEF0A`.
- Input immutability: all eight materialized project/variant trees match the
  main-tree source snapshot excluding `out/`, and none contains `out/`;
  `outputs/r6/input-immutability.json` SHA-256
  `9BEC55567795A32D5F9F1E9C52FA56E3505E6631DD3D9F5423D935D5BE8B78BC`.

## Revealed boundaries and retained work

- `general-empty-array` still exposes the separate
  `readonly never[] = dev ? Object.freeze([]) : []` contextual issue (one extra
  TS2322 in the probe; Vue `shared/src/general.ts:6` remains among the 45
  residual Vue diagnostics). It was not included in this change.
- Residual Vue diagnostics are 45 and Hono 60 in this tree; inherited broader
  gaps remain untouched, and this short targeted run makes no performance claim.

## Evidence layout

`artifacts/night/vueMore/inputs/` holds independent probes and materialized r6
inputs; `baseline/` holds pinned-Go probe/emit outputs, managed `9e032c3`
diagnostics/artifacts, and baseline binaries outside the input trees; `outputs/`
holds AOT probes, AOT r6 check/emit diagnostics/artifacts, audit JSONs, publish
binary, and TRX.
