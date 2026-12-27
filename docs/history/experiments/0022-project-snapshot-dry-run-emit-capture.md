# Experiment 0022: ProjectSnapshot dry-run emit capture

Date: 2026-12-27 (Asia/Shanghai)

Base: `a2df236202d323d5bfdaf8d8614e9ef88b098378`

## Accepted: emit preflight inside the snapshot capture scope

Audit finding A-1 identified that `ProjectSnapshot.CreateCore` and
`ProjectSnapshot.Update` captured only `Compiler.CompileProject(..., emit: false)`.
Declaration emission can perform additional `CompilationFileSystem` queries for
JSON declaration inference, package scopes, and candidate module specifiers.
After snapshot fallback reads were closed, those emit-only queries became
`NotCaptured` observations and could change `.d.ts`/`.d.ts.map` bytes.

The fix adds an internal `writeEmit` parameter to the `Compiler.CompileProject`
core path and threads it to `EmitFiles`. Snapshot capture replaces its single
check-only compile with one `emit: true, writeEmit: false` compile. Emit artifact
generation still reuses the normal `EmitFiles` pipeline, while `WriteFileEmit`
is skipped in dry-run mode, so no output directory or file is created. The
compile is not run a second time, and the returned mutable `CompilerProject` is
discarded rather than stored in the snapshot.

## Reproduction before the fix

The focused test uses NodeNext module/moduleResolution, `resolveJsonModule`,
`noResolve`, declaration and declarationMap, `rootDir: "."`, and `outDir: "out"`.
It has a root `package.json` with `type: commonjs`, a `sub/package.json` with
`type: module`, a namespace-imported `sub/data.json`, a `sub/format.ts` import
that exercises declaration candidate resolution, and `src/main.ts`.

Before the fix, both Create and Update reported 6 uncaptured queries. The
unique uncaptured observations were `DirectoryExists` on `sub`, `DirectoryExists`
on `sub/data.json`, and `FileExists` on `sub/data.json`. Both snapshot paths
emitted:

```text
export declare const payload: any;
//# sourceMappingURL=main.d.ts.map
```

The physical one-shot emitted the inferred JSON object shape:

```text
export declare const payload: {
    name: string;
    version: number;
};
//# sourceMappingURL=main.d.ts.map
```

## Rejected alternatives

- Running a second `CompileProject(..., emit: true)` after the existing
  `emit: false` call was rejected because it repeats validation, module-graph
  construction, binding, and checking. Replacing the existing capture compile
  with a single dry-run emit compile captures the same queries without that
  duplicated work.
- Patching only the JSON package-scope call site or pre-seeding individual
  resolver lookups was rejected because it leaves other emit-only candidate
  resolution and JSON reads outside the recording boundary. The dry-run passes
  through the existing emitter so current and future emit-only input queries are
  observed uniformly.

## Verification

- New tests cover Create and Update, `NotCapturedQueryCount == 0`, exact emitted
  path-set and byte parity with physical one-shot output, no output writes during
  Create/Update or `CompileAsync(emit: false)`, normal writes for
  `CompileAsync(emit: true)`, and unchanged re-emission after changing or deleting
  disk `sub/package.json` and `sub/data.json`.
- Release build succeeded.
- Serial targeted run (`-m:1`, one testhost) filtered to
  `ProjectSnapshotOverlayTests`, `ProjectSnapshotLifecycleTests`,
  `SessionBoundary`, and the new `ProjectSnapshotEmitCaptureTests`: 98 passed,
  0 failed, 0 skipped.
- No full xUnit run or performance claim was made in this isolated repair.
