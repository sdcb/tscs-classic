# Experiment 0060: lsp4 completion and signatureHelp integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `602a810` (int3); prerequisite: `4d638c6` (Experiment 0059 life3).
- Item commit: `e22ed8a` (`feat: integrate lsp4 completion and signature help`, 23 files,
  +3,545/-104): Core query/checker changes, new `SemanticQueryLexicalContext.cs` and
  `SignatureHelpContracts.cs`, `ProjectAnalysisCoreQueryTests.cs`, LSP dispatch/response code,
  updated smoke and new completion/signature scripts with checked-in fixtures.
- Read-only source: `../tscs-day-lsp-1230` on `day/lsp-1230`, dirty with cumulative
  lsp1–lsp4 query fixes. Twenty-one non-intersecting files are SHA-256 identical to sibling;
  `tools/Lsp/LspServer.cs` and `Compilation.cs` were 3-way merged to preserve all life3 and
  inc2 changes (0 conflict markers). The conflicting sibling numbering was not copied.
- Status: **Accepted**. No new regression and no fix/revert required.

## Merged implementation

- Completion protocol now advertises `completionProvider` (`.` trigger) and serves scoped
  identifiers/member/property/parameter candidates with UTF-16 ranges and text edits;
- `SemanticQueryRecorder` / `Checker` record generation-local completion scope facts,
  default-parameter visibility, overload/call signature facts, and query-only recovery for
  syntax-error modules with diagnostics restored to pre-bind lengths;
- new `SemanticQueryLexicalContext` masks comments and string/template/regex literals (while
  allowing template interpolation) and `var` scope binding matches pinned Go full-scope rules;
- `textDocument/signatureHelp` is wired through the existing query lease path with Go-aligned
  trigger characters `(`, `,`, `<` and retrigger `)`, nested/overclosed-call fallback,
  syntactic-owner filtering, overload/generic/UTF-16 parameter accounting, and null results
  outside calls;
- `Compilation.cs` keeps inc2 graph/semantic-session changes while adding lsp4's query-index
  recovery block; `LspServer.cs` keeps life3's session cancellation/disk refresh/cumulative
  paths while adding lsp4 dispatch/response/parsing.

## Verification

- `ProjectAnalysisCoreQueryTests`: **21/21**; `IncrementalColdDifferentialTests`: **5/5**.
- Life3 + lsp4 combined targeted: snapshot consistency **6/6**, related cohort **27/27**.
- Existing protocol smoke: **8/8** groups PASS; completion protocol regression: **23** checks
  PASS; signatureHelp protocol regression: **20** checks PASS.
- Three review-counterexample batches: life consistency **6/6**, lsp2 lexical **13/13**
  (comment/string/template/regex/var/late-declaration cases), lsp4 review **4/4** (closed/
  top-level call, object-literal comma, default-parameter earlier visibility).
- EditLab small editing-journey: 1 warmup + 2 measured, 2/2 tscs, 2/2 Go, 2/2 differential,
  0 timeouts/server errors/critical differences (14 informational), timeout-guard PASS.
- Current-Core observer cold differential (`observe --driver semantic`): 7 generations,
  56/56 assertions PASS, 20 semantic skips, 2 fallbacks; default syntax driver remains
  `SyntaxReuseSession+ProjectSnapshot`.
- Combined full gate against int3 `602a810`: 13/13 stages exit 0; full serial xUnit
  **4,212/4,212** (TRX `E06B5ACB…6C5B6`), AOT `CA38CD82…54B0E0` (17,806,848 B, Version
  0.4.0), frozen 105 61/28/16 (105/105 identical to int3), official 949 749/70/130 (949/949
  identical to int3, 944 stdout exact Go), r6 check/emit Vue 54/Hono 67/routing 0 /
  ts-essentials 0 with v3 `noNewRegressions=true` and direct Go audit **922/922** byte-identical
  (0 changed vs int3), typeNeg 45/60 Go-exact and 60/60 int3-exact, LSP/Watch smokes and
  audits PASS.

## Boundaries

Legacy performance/no-formal-sample boundary remains. SignatureHelp still covers basic
`CallExpression` forms only; constructor/type-parameter/JSDoc/JSX/union-intersection sorting
and full Go overload ordering are deferred. No performance claim is made.
