# Experiment 0220: night1231 real frozen-project replay (type-fest, ky, react-hook-form)

- Date: 2026-12-31 (Asia/Shanghai), 060 night shift / `real`. **Baseline/tool record migrated from read-only `p06-real` as Experiment 0220.** The original replay made no product, test, version, configuration, or frozen-input change; independent preserved-tool replay and post-fix revalidation are Experiment 0222. No push, release, tag, deployment, network access, or performance claim was made.
- Provenance: pinned `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (`Version 7.1.0-dev`). Candidate baseline `30e7774afaab44d46b64dcc9c80e2310b5642513` clean checkout; existing AOT `tscs.exe` 19,961,856 B, SHA-256 `8123E6BB7EF85D8813720AA63FDC5E766556A73A41E1CC318DC08B51CEC3EDBB` (`Version 0.5.0`), unchanged across the replay.
- Original evidence root: `artifacts/night/real/runs/20261231-r3/` (inputs, fixed-Go baselines, AOT outputs, and comparisons separated). Original replay tool: `artifacts/night/real/tools/replay-frozen-projects.ps1`, SHA-256 `595FDCDDBF852E7EFF6C72F9FDA36223C9214CE1A6A277A6C1F92F78D199EA8F`; preserved verbatim for a2 at `artifacts/night/a2/scripts/provenance/real/replay-frozen-projects.ps1` with the same hash. Summary JSON SHA-256 `519EEBEE722C4353454704AC59602E2E88BD8D4812DDF480B0F470AAB5D2D62E`; log SHA-256 `4898AF0396E1DA05588564471F6B5B1E6EB2DDDA753D1CCC101DA5A60CF63994`.

## Frozen-input scope and gaps

- The seven batch manifests under `benchmarks/real-projects/` define 20 unique frozen projects. `type-fest` is frozen in `20261223`; `ky` and `react-hook-form` are frozen in `20261225-r5`. The selected three are distinct projects not present in the current r6 set (`vue`, `hono`, `routing-controllers`, `ts-essentials`), with distinct source tree digests. `type-fest` was already frozen historically and is revalidated here at `30e7774`, not presented as a newly frozen corpus entry.
- Missing from all frozen manifests and main-tree artifact/history searches: **Immer**, **Zustand**, **RxJS**, and **TanStack Query**. A local unmanifested scratch checkout of `zustand@5.1.1` exists from r4 exploration, but it has no manifest entry, frozen source manifest, or tree digest and was excluded under the frozen-input-only constraint. No package was fetched, and no existing input was modified.
- The frozen checkouts were read through their absolute paths; the replay copied the manifest-listed files into run-local inputs, verified every file/config SHA-256 and tree digest before execution, and re-verified both the shared checkout and materialized inputs after execution.

| Project | Frozen batch / version | Commit | Frozen files / bytes | Frozen tree SHA-256 | Source-manifest SHA-256 |
| --- | --- | --- | ---: | --- | --- |
| `type-fest` | `20261223`, `v5.9.0` | `3919b6481ab4c7a1316a6fed9da20b58e470e6a4` | 218 / 503,137 | `E41FDAB09C051FB33D34B53E134B041A6327B92D8ADCD2DFE850C62C5FACB5FC` | `B8A8EF408FCBCE1D425D79A26ECB52049C34D7304C96A81BD4765266C7F76DF7` |
| `ky` | `20261225-r5`, `v2.3.0` | `253f2974a1c8e61f885a62206471e4e3972518b5` | 35 / 199,717 | `9E871E2C12BCC0831B8E83A46826F55479262A2F0B33E344E8CFDCEE3A1F50DE` | `22A36551FAC80B14FB2A07E1ED65342256CD53E2829E52329D6DCC97EA0F54E2` |
| `react-hook-form` | `20261225-r5`, `v7.94.0` | `236477d0660dc03c99f8f194a0c3399dce7fe229` | 169 / 2,143,577 | `F7116DACF1D18501CAFC45F3A7E1C0A76F66A8642D5A76E149778BE45B16EC72` | `CB424C59B90A50F89E295661B3FCF0C3BC3CE95440F709A21FDA89CD227988E7` |

- Config SHA-256: `type-fest` check `4C069F88903149D1DA76C3B208FF935F643D8716E1C12061D1EC17C1C35CE835`; `ky` check `7B9C29F107CB2506455686A9B457FAE73A109741CB5AFE0EC76F13494C420CA5` and emit `F040CD3603780643EB0DE6A84505B1DC24DBD6A4E1424B81196888C99144EB97`; `react-hook-form` check `843DBA8B6536C1D53842B689F534D99BE7DF1D569FB65432C9E5E7B31B1D898B` and emit `5BABD7A1446B191B45EDFCC05437F1D8DFD2C0306F51A28D8A0FFD87D898FF94`.
- Coverage boundaries: these are frozen source subsets compiled under one fixed config per variant, not full upstream repositories or test suites. `type-fest` is declaration-only (`index.d.ts` and `source/**/*.d.ts`, `noEmit`, `skipLibCheck: false`, `types: []`) so emit artifacts are not applicable. `ky` covers `source/**/*.ts` with NodeNext/erasable-syntax options (`skipLibCheck: true`, `types: []`), check plus emit with source maps. `react-hook-form` covers `src/**/*.ts(x)` with `src/__tests__/**`, `src/__typetest__/**`, and `src/**/*.test.ts(x)` excluded; check is `noEmit`, emit uses `target: es2018`, `jsx: react`, `rootDir: src`, `outDir: out`. No runtime behavior, test execution, or performance is claimed.

## Diagnostic and artifact comparison

Each variant ran `--project <work> --pretty false` against fixed Go and the `30e7774` AOT in separate fresh work copies. Diagnostic comparison uses the existing real-project canonical block/global-line multiset (path, line, column, severity, code, message, continuations). Raw stdout equality and LF-normalized stdout equality are reported separately; no skip cases exist in this replay.

| Project / variant | Go exit:diag | AOT exit:diag | Diagnostic result | Raw stdout | LF-normalized stdout | Emitted artifacts |
| --- | --- | --- | --- | --- | --- | --- |
| `type-fest` check | 2:3 | 2:3 | **pass**, 0 missing / 0 extra (TS2307×2, TS2304×1) | not exact (304 B vs 307 B) | exact | N/A (`noEmit`) |
| `ky` check | 0:0 | 2:7 | **fail**, 0 missing / 7 extra | not exact | not exact | N/A (`noEmit`) |
| `ky` emit | 0:0 | 2:7 | **fail**, 0 missing / 7 extra | not exact | not exact | **62/62** files, 0 missing / 0 extra / **2 changed** |
| `react-hook-form` check | 0:0 | 2:27 | **fail**, 0 missing / 27 extra | not exact | not exact | N/A (`noEmit`) |
| `react-hook-form` emit | 0:0 | 2:27 | **fail**, 0 missing / 27 extra | not exact | not exact | **120/120** files, 0 missing / 0 extra / 0 changed (byte-identical) |

- Aggregate executed variants: **5/5 completed, 0 skipped; 1/5 full pass; 1/5 exit-code matches; 1/5 canonical diagnostic matches; 1/5 LF-normalized stdout exact; 0/5 raw stdout exact; 5/5 stderr raw and normalized exact; emit artifact match 1/2 variants.**
- `ky` candidate-only diagnostic codes: TS2322×3, TS2345, TS2578, TS2349, TS7006. Its changed emitted artifacts are `core/constants.js` and `core/constants.js.map` (0 missing, 0 extra).
- `react-hook-form` candidate-only diagnostic codes: TS2339×10, TS7006×5, TS2322×4, TS2345×4, TS7030, TS2698, TS7053, TS7015. Its 120 emitted files are byte-identical even though the candidate exits 2.
- `type-fest`'s 304/307-byte raw stdout difference is the three-line LF versus CRLF encoding; canonical diagnostics and LF-normalized stdout match exactly.
- Current `30e7774` AOT does not reproduce the zero-diagnostic `ky`/`react-hook-form` counts stated in the historical 2026-12-25 log; the present frozen replay retains **7** and **27** candidate extra diagnostics as baseline gaps. No product fix was attempted.

## Rejected harness attempts and remaining boundaries

- `runs/20261231-r1` (rejected before compilation): PowerShell parameter `$Selection` and loop variable `$selection` collided case-insensitively, yielding an empty batch path.
- `runs/20261231-r2` (rejected after a partial `type-fest` Go invocation, before comparison): an empty `byte[]` property was unrolled to `$null` when returning the process result object. `r3` fixes both harness issues with `$ProjectSelection` and base64 transport of raw streams. Both rejected run directories are retained unchanged.
- Remaining frozen-corpus gaps are Immer, Zustand, RxJS, and TanStack Query (full project inputs absent; unmanifested Zustand checkout ineligible). Remaining product gaps found in this bounded replay are the `ky`/`react-hook-form` candidate diagnostics and the two changed `ky` emit artifacts above. The known r6 check/emit and 922-byte direct-Go gates were not rerun because this task changed no product code.
