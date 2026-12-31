# Experiment 0246: night0101 rcRehearse win-x64 release package rehearsal

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0243; it is assigned anchor Experiment 0246 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `rcRehearse`.
- Status: **accepted local win-x64 release-package rehearsal; verification-only, no product
  logic or test change, no release action, and no performance claim.**
- Base: `%WORKSPACE%/p06-rcRehearse` at HEAD
  `857f20341c03b7a4a206465dae992d891c59aedf`.
- Provenance retained from the handoff: pinned Go checkout
  `%USERPROFILE%/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle
  `%USERPROFILE%/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Neither sibling checkout was modified or invoked by this release-only rehearsal.
- Scope boundary: the handoff baseline (`30e7774`; 4,624 tests; 105 = 74/15/16 raw 81/89;
  949 = 754/65/130 raw 819/819; TypeNeg 49/60; Vue 33, Hono 39, other 0) remains the
  authoritative correctness baseline and was not regenerated here. No full xUnit, R6 check/emit,
  or 922-byte comparison was run because this round changes no compiler logic or emit path.

## Six version-surface overlay

The six files were copied from `%WORKSPACE%/p06-releasePrep` and match
`artifacts/night/prep2/baselines/validated-version-surfaces.json` byte-for-byte:

| File | Bytes | SHA-256 |
| --- | ---: | --- |
| `Directory.Build.props` | 952 | `5661F30BFF306FE4BC6073703B665D9002F1E42C397545B5C074497CDE6D9FE8` |
| `src/TypeScriptCS.Core/CompilerVersion.cs` | 158 | `8F21EC39B0F89BD5BD3B6DC1256181AF40DF3297E7912310D27A5732A2B72F8A` |
| `tools/Lsp/LspServer.cs` | 63,949 | `A40824D464D0F01652981AD5311F47390015D78D898A7D491BAECEA33A297426` |
| `tests/TypeScriptCS.Tests.OomProbe/Program.cs` | 2,029 | `4EA16DC3146607FE2DDEF69B1BA6EEFA32B3DC4DD8DC5F26DD40F1F746685FE5` |
| `eng/real-projects.ps1` | 81,500 | `6C5068777F71DFD3D38E4FEC0447E540F0B65A71A8CB8DEC04E61115D1AD30AD` |
| `eng/vscode-check.ps1` | 45,684 | `823FA3A943F1361420800E7BE1BA5A15082DD61FFFDE3966913BD715A34F9962` |

The tracked source delta is exactly six one-line version replacements from `0.5.0` to `0.6.0`.
The release workflow was not edited; `.github/workflows/release.yml` is 13,378 bytes with
SHA-256 `BCED28FEE617BE7584E4116E4FAE164C548FD242075646AAC4625793F58F0A67`.

## Offline build and genuine win-x64 artifacts

Restore used only the read-only local hierarchy `%USERPROFILE%/.nuget/packages`, with no remote
source passed, into a fresh ignored cache. Every MSBuild entry used `-m:1 -nr:false`, disabled
build servers and shared compilation, and set `NuGetAudit=false`. The workflow's `dotnet pack`
commands ran for Core and CLI with `-c Release -o artifacts/packages --no-restore`; the workflow's
AOT shape ran as `dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64
 -p:PublishAot=true --self-contained true -o publish/win-x64` with `--no-restore` after the
corresponding offline restore. `vcvars64.bat` was discovered through `vswhere.exe` for the C++
linker environment.

| Genuine local artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `Sdcb.TypeScriptCS.Cli.0.6.0.nupkg` | 3,198,329 | `A86A1D00A2BB60DA905729EFCEB88C0287DD51D736FBFC4221383A4AF9B05967` |
| `Sdcb.TypeScriptCS.Cli.0.6.0.snupkg` | 751,519 | `401C522790BFE11892201BB48E654AC7F5083BA501CA0C3A2CFCB13184196FAA` |
| `Sdcb.TypeScriptCS.Core.0.6.0.nupkg` | 2,373,906 | `0AFCC9DAE199306C93EF2C6AF656E3F166F18B80DF8D91F93BFA4D8834BD22C4` |
| `Sdcb.TypeScriptCS.Core.0.6.0.snupkg` | 739,089 | `F18A90B3D4095F05D070A8EBCCF0FE360FDADFA237A1BE92CF2FF7ACE77610BC6` |
| `publish/win-x64/tscs.exe` (Native AOT) | 20,044,800 | `C273689B7A2E311A6F8E228A30C7C33CA13FBF33898EE075AA37EBAB8B171CE0` |
| `dist/tscs-0.6.0-win-x64.zip` | 7,698,812 | `2F485877596379047A1A34D9C7F2C3B543C04D04E86BA61695B809002F20D7F3` |

The Windows packaging step copied the AOT executable, repository `LICENSE` and
`THIRD_PARTY_NOTICES.md`, wrote the workflow's four-line `README.txt`, and used
`Compress-Archive -CompressionLevel Optimal`. The actual archive has exactly four rooted file
entries under `tscs-0.6.0-win-x64/`: `LICENSE`, `README.txt`, `THIRD_PARTY_NOTICES.md`, and
`tscs.exe`. Extracting it in a fresh directory and running the extracted executable produced
`Version 0.6.0` and compiled the frozen smoke fixture to `out/index.js`.

## Package contents, isolated install, and Core consumption

- `eng/verify-linqpad-package.ps1` verified all six LINQPad samples in the genuine Core package.
- The genuine AOT executable and the extracted zip executable both reported `Version 0.6.0`
  and compiled the smoke fixture.
- `dotnet tool install` used the local package directory as its only source, a fresh isolated
  `NUGET_PACKAGES`/CLI-home/cache tree, and installed `Sdcb.TypeScriptCS.Cli` `0.6.0` as a
  local tool. The installed tool reported `Version 0.6.0` and compiled the smoke fixture.
- The release-workflow Core consumer example was created in a fresh directory with
  `dotnet new console --framework net11.0 --no-restore`, added `Sdcb.TypeScriptCS.Core`
  `0.6.0` from the local feed, and compiled the unmodified workflow parser/AST program. Serial
  restore/build and `dotnet run --no-build --no-restore` printed
  `Parsed 1 statement(s): SourceFile`; `project.assets.json` contained
  `Sdcb.TypeScriptCS.Core/0.6.0` and only the fresh isolated package folder.
- The OOM probe executable printed `Version 0.6.0`. The LSP initialize/shutdown probe returned
  `serverInfo.name=tscs-lsp`, `serverInfo.version=0.6.0`, a null shutdown result, empty stderr,
  and exit 0.

All **31/31** recorded assertions in `smoke-summary.json` passed. These are targeted release
surface checks, not compiler regression or performance measurements.

## rcTools final acceptance verifier review

The read-only final verifier is
`%WORKSPACE%/p06-rcTools/artifacts/night/rcTools/scripts/Test-ReleaseAcceptance.ps1`
(SHA-256 `E29BE3A39160B27C76119241B0E9DDFF9F4199CCEBB00F7DC3379A6D48A23F73`).

- Against the genuine five-attachment win-x64-only local candidate plus its five-line
  `SHA256SUMS.txt`, the verifier exited 1 at `assets.exact-set`: it expects the full 11
  attachments plus manifest (12 files) and found 6 entries. This is the correct full-release
  contract, not a product failure.
- To test version/RID recognition end-to-end without mislabeling placeholders as binaries, an
  isolated probe directory combined the five genuine local assets with six explicitly synthetic
  non-win-x64 zip witnesses carrying platform magic sentinels. Provenance records each as
  `synthetic=true`, `executedByAcceptance=false`, and never release-uploadable. No synthetic zip
  is in the genuine local candidate.
- On that recognition probe, the verifier exited 0 with **26/26 PASS** and
  `inputUnchanged=true`. In particular `packages.nuspec`, `packages.license`,
  `packages.structure`, `win-x64.extract`, `win-x64.version`, `ts.valid`, `ts.invalid`,
  `dotnet-tool.offline-install`, `dotnet-tool.version`, `dotnet-tool.valid-ts`,
  `dotnet-tool.invalid-ts`, `core.offline-restore`, `core.offline-build`, and `core.api-smoke`
  all ran against genuine `0.6.0` assets. Thus the final verifier recognizes version `0.6.0`
  and executes the real `tscs-0.6.0-win-x64.zip`.

The verifier is ready for a full genuine candidate, but a complete real-asset acceptance run
still requires building/attaching the other six platform archives and regenerating the full
11-line manifest. The recognition probe does not substitute for those genuine binaries.

## Retained rejected attempts

- `artifacts/night/rcRehearse/outputs/runs/r1`: the local harness logger rejected an empty
  `stderr` string after the first offline Core restore, before any package or AOT was built.
  The logger was fixed with `AllowEmptyString`; all `r1` files were retained unchanged.
- `artifacts/night/rcRehearse/outputs/runs/r2`: the first smoke continuation expected a separate
  root-directory zip entry. The actual workflow `Compress-Archive` emitted four file entries,
  which rcTools permits. `baselines/expected-contract.json` was left unchanged;
  `baselines/archive-entry-correction.json` records the correction, and continuation reused the
  already generated artifacts without deleting or regenerating them.
- The first `r2` finalizer pass completed package inspection and `final-summary.json`, then
  stopped computing total manifest bytes from an ordered-dictionary key with
  `Measure-Object -Property`. A separate manifest-only continuation wrote the manifest while
  preserving the earlier files unchanged.

## Evidence and write boundary

Independent ignored evidence is under `artifacts/night/rcRehearse/`, with `baselines/`,
`inputs/`, `scripts/`, and `outputs/runs/r2/` separated. No prior evidence was deleted or
overwritten. No commit, push, tag, upload, release, deployment, remote package publish, network
command, configuration edit, test weakening, or performance claim occurred. The workflow-shaped
build also left its generated `artifacts/packages/`, `publish/win-x64/`, and `dist/` outputs in
this worktree; evidence copies and hashes are retained under `outputs/runs/r2/local-release/`.
