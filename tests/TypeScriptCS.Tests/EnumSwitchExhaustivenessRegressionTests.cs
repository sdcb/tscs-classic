using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class EnumSwitchExhaustivenessRegressionTests
{
    private const string MissingReturnMessage =
        "Function lacks ending return statement and return type does not include 'undefined'.";

    [Fact]
    public void ExhaustiveLocalConstAndRegularEnumSwitchesNeedNoTrailingReturn()
    {
        Assert.Empty(CompileCheck("""
            const enum CommitType { Current, Incoming, Both }
            function commitTypeToString(type: CommitType): string {
              switch (type) {
                case CommitType.Current: return 'current';
                case CommitType.Incoming: return 'incoming';
                case CommitType.Both: return 'both';
              }
            }

            enum Color { Red, Green, Blue }
            function colorName(color: Color): string {
              switch (color) {
                case Color.Red: return 'red';
                case Color.Green: return 'green';
                case Color.Blue: return 'blue';
              }
            }
            """));
    }

    [Fact]
    public void ExhaustiveEnumSwitchesThroughNamedAndNamespaceImportsNeedNoTrailingReturn()
    {
        var diagnostics = CompileProject(
            ("interfaces.ts", """
                export const enum CommitType { Current, Incoming, Both }
                export enum Direction { Up, Down }
                """),
            ("index.ts", """
                import * as interfaces from './interfaces';
                import { CommitType, Direction } from './interfaces';

                function namespaceConstEnum(type: interfaces.CommitType): string {
                  switch (type) {
                    case interfaces.CommitType.Current: return 'current';
                    case interfaces.CommitType.Incoming: return 'incoming';
                    case interfaces.CommitType.Both: return 'both';
                  }
                }

                function namedConstEnum(type: CommitType): string {
                  switch (type) {
                    case CommitType.Current: return 'current';
                    case CommitType.Incoming: return 'incoming';
                    case CommitType.Both: return 'both';
                  }
                }

                function namedRegularEnum(direction: Direction): string {
                  switch (direction) {
                    case Direction.Up: return 'up';
                    case Direction.Down: return 'down';
                  }
                }

                function namespaceRegularEnum(direction: interfaces.Direction): string {
                  switch (direction) {
                    case interfaces.Direction.Up: return 'up';
                    case interfaces.Direction.Down: return 'down';
                  }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void MissingEnumMemberStillReportsTs2366()
    {
        var diagnostics = CompileProject(
            ("interfaces.ts", """
                export const enum CommitType { Current, Incoming, Both }
                export enum Direction { Up, Down }
                """),
            ("index.ts", """
                import * as interfaces from './interfaces';
                import { CommitType, Direction } from './interfaces';

                function missingNamespaceMember(type: interfaces.CommitType): string {
                  switch (type) {
                    case interfaces.CommitType.Current: return 'current';
                    case interfaces.CommitType.Incoming: return 'incoming';
                  }
                }

                function missingNamedImportMember(type: CommitType): string {
                  switch (type) {
                    case CommitType.Current: return 'current';
                    case CommitType.Both: return 'both';
                  }
                }

                function missingRegularEnumMember(direction: Direction): string {
                  switch (direction) {
                    case Direction.Up: return 'up';
                  }
                }
                """));

        Assert.Equal([4, 11, 18], diagnostics.Select(static item => item.Line).ToArray());
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(2366, diagnostic.Code);
            Assert.Equal(MissingReturnMessage, diagnostic.Message);
        });
    }

    [Fact]
    public void EnumSwitchControlFlowPreservesDefaultBreakFallthroughAndReturnRules()
    {
        var diagnostics = CompileCheck("""
            const enum CommitType { Current, Incoming, Both }

            function groupedFallthrough(type: CommitType): string {
              switch (type) {
                case CommitType.Current:
                case CommitType.Incoming:
                  return 'both';
                case CommitType.Both:
                  return 'both';
              }
            }

            function caseBreakStillFallsOut(type: CommitType): string {
              switch (type) {
                case CommitType.Current:
                  break;
                case CommitType.Incoming:
                  return 'incoming';
                case CommitType.Both:
                  return 'both';
              }
            }

            function defaultBreakStillFallsOut(type: CommitType): string {
              switch (type) {
                case CommitType.Current:
                  return 'current';
                case CommitType.Incoming:
                  return 'incoming';
                case CommitType.Both:
                  return 'both';
                default:
                  break;
              }
            }

            function defaultReturnCoversMissingCase(type: CommitType): string {
              switch (type) {
                case CommitType.Current:
                  return 'current';
                default:
                  return 'other';
              }
            }

            function finalCaseFallsOut(type: CommitType): string {
              switch (type) {
                case CommitType.Current:
                  return 'current';
                case CommitType.Incoming:
                  return 'incoming';
                case CommitType.Both:
                  break;
              }
            }
            """);

        Assert.Equal([13, 24, 46], diagnostics.Select(static item => item.Line).ToArray());
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(2366, diagnostic.Code);
            Assert.Equal(MissingReturnMessage, diagnostic.Message);
        });
    }

    [Fact]
    public void ExplicitNumericAndMemberUnionEnumSwitchesResolveImportedMembersByValue()
    {
        var diagnostics = CompileProject(
            ("codes.ts", """
                export const enum Code { Start = 10, Middle = 4, End = 80 }
                export enum Status { Ready = 3, Busy = 9 }
                """),
            ("index.ts", """
                import * as codes from './codes';
                import { Code, Status } from './codes';

                function namespaceCode(code: codes.Code): string {
                  switch (code) {
                    case codes.Code.Start: return 'start';
                    case codes.Code.Middle: return 'middle';
                    case codes.Code.End: return 'end';
                  }
                }

                function namedStatus(status: Status): string {
                  switch (status) {
                    case Status.Ready: return 'ready';
                    case Status.Busy: return 'busy';
                  }
                }

                function memberUnion(type: codes.Code.Start | codes.Code.Middle | codes.Code.End): string {
                  switch (type) {
                    case codes.Code.Start: return 'start';
                    case codes.Code.Middle: return 'middle';
                    case codes.Code.End: return 'end';
                  }
                }

                function missingMiddle(code: Code): string {
                  switch (code) {
                    case Code.Start: return 'start';
                    case Code.End: return 'end';
                  }
                }
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((27, 2366, MissingReturnMessage),
            (diagnostic.Line, diagnostic.Code, diagnostic.Message));
    }

    [Fact]
    public void ExhaustiveSwitchesPreserveNarrowingForTrailingNeverChecks()
    {
        Assert.Empty(CompileCheck("""
            declare function assertNever(x: never): never;

            const enum Choice { Yes, No }
            type YesNo = Choice.Yes | Choice.No;
            type Item =
              | { kind: Choice.Yes; a: string }
              | { kind: Choice.No; b: string };

            function enumLiteralUnion(x: YesNo) {
              switch (x) {
                case Choice.Yes: return 'yes';
                case Choice.No: return 'no';
              }
              return assertNever(x);
            }

            function enumType(x: Choice) {
              switch (x) {
                case Choice.Yes: return 'yes';
                case Choice.No: return 'no';
              }
              return assertNever(x);
            }

            function discriminantRoot(x: Item) {
              switch (x.kind) {
                case Choice.Yes: return x.a;
                case Choice.No: return x.b;
              }
              return assertNever(x);
            }

            function literalUnion(x: 'a' | 'b') {
              switch (x) {
                case 'a': return 'a';
                case 'b': return 'b';
              }
              return assertNever(x);
            }

            function typeofUnion(x: string | number) {
              switch (typeof x) {
                case 'string': return x.length;
                case 'number': return x.toFixed();
              }
              return assertNever(x);
            }
            """));
    }

    [Fact]
    public void NonExhaustiveSwitchesReportResidualArgumentAtNever()
    {
        var diagnostics = CompileCheck("""
            declare function assertNever(x: never): never;

            const enum Choice { Yes, No }
            type YesNo = Choice.Yes | Choice.No;

            function missingEnum(x: YesNo) {
              switch (x) {
                case Choice.Yes: return 'yes';
              }
              return assertNever(x);
            }

            function missingLiteral(x: 'a' | 'b' | 1 | 2) {
              switch (x) {
                case 'a': return 'a';
                case 'b': return 'b';
                case 1: return 'one';
              }
              return assertNever(x);
            }
            """);

        Assert.Equal(
            [
                (10, 22, 2345, "Argument of type 'Choice.No' is not assignable to parameter of type 'never'."),
                (19, 22, 2345, "Argument of type '2' is not assignable to parameter of type 'never'."),
            ],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code, item.Message)).ToArray());
    }

    [Fact]
    public void UnreachableCodeAfterReturnKeepsDeclaredFlowType()
    {
        var diagnostics = CompileCheck("""
            function afterReturn(x: string | number) {
              if (typeof x === 'string') {
                return;
                x.toUpperCase();
              }
              return;
              x.toFixed();
            }
            """);

        Assert.Equal([(4, 7, 2339), (7, 5, 2339)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Contains("does not exist on type 'string | number'.", diagnostics[0].Message);
        Assert.Contains("does not exist on type 'string | number'.", diagnostics[1].Message);
    }

    [Fact]
    public void UnreachableAssignmentAfterExhaustiveSwitchFallsBackToDeclaredType()
    {
        var diagnostic = Assert.Single(CompileCheck("""
            declare function assertNever(x: never): never;
            function afterAssignment(x: 'a' | 'b') {
              switch (x) {
                case 'a': return 'a';
                case 'b': return 'b';
              }
              x = 'a';
              return assertNever(x);
            }
            """));

        Assert.Equal((8, 22, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains(
            "Argument of type '\"a\" | \"b\"' is not assignable to parameter of type 'never'.",
            diagnostic.Message);
    }

    [Fact]
    public void ExplicitDefaultTerminationUsesDeclaredFlowAfterExhaustiveSwitch()
    {
        var diagnostic = Assert.Single(CompileCheck("""
            declare function assertNever(x: never): never;
            function f(x: "a" | "b") {
              switch (x) {
                case "a": return;
                case "b": return;
                default: return;
              }
              return assertNever(x);
            }
            """));

        Assert.Equal((8, 22, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains(
            "Argument of type '\"a\" | \"b\"' is not assignable to parameter of type 'never'.",
            diagnostic.Message);
    }

    [Fact]
    public void UnreachableUpdateExpressionsFallBackToDeclaredType()
    {
        var diagnostics = CompileCheck("""
            declare function assertNever(x: never): never;

            function postfixIncrement(x: 1 | 2) {
              switch (x) {
                case 1: return "one";
                case 2: return "two";
              }
              x++;
              return assertNever(x);
            }

            function prefixIncrement(x: 1 | 2) {
              switch (x) {
                case 1: return "one";
                case 2: return "two";
              }
              ++x;
              return assertNever(x);
            }

            function postfixDecrement(x: 1 | 2) {
              switch (x) {
                case 1: return "one";
                case 2: return "two";
              }
              x--;
              return assertNever(x);
            }
            """);

        Assert.Equal(
            [(9, 22, 2345), (18, 22, 2345), (27, 22, 2345)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.All(diagnostics, diagnostic => Assert.Contains(
            "Argument of type '1 | 2' is not assignable to parameter of type 'never'.",
            diagnostic.Message));
    }

    [Fact]
    public void UnreachableCompoundAssignmentsRegisterDeclaredFallback()
    {
        var diagnostics = CompileCheck("""
            declare function assertNever(x: never): never;

            function compoundAdd(x: 1 | 2) {
              switch (x) {
                case 1: return "one";
                case 2: return "two";
              }
              x += 1;
              return assertNever(x);
            }

            function compoundMinus(x: 1 | 2) {
              switch (x) {
                case 1: return "one";
                case 2: return "two";
              }
              x -= 1;
              return assertNever(x);
            }
            """);

        Assert.Equal(
            [(8, 3, 2322), (9, 22, 2345), (17, 3, 2322), (18, 22, 2345)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal("Type 'number' is not assignable to type 'never'.", diagnostics[0].Message);
        Assert.Equal("Type 'number' is not assignable to type 'never'.", diagnostics[2].Message);
        Assert.All(new[] { diagnostics[1], diagnostics[3] }, diagnostic => Assert.Contains(
            "Argument of type '1 | 2' is not assignable to parameter of type 'never'.",
            diagnostic.Message));
    }

    private static (int Line, int Column, int Code, string Message)[] CompileCheck(string source) =>
        CompileProject(("index.ts", source));

    private static (int Line, int Column, int Code, string Message)[] CompileProject(
        params (string Path, string Content)[] files)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "esnext",
                ["module"] = "esnext",
                ["strict"] = true,
                ["noEmit"] = true,
                ["skipLibCheck"] = true,
            },
            ["files"] = files.Select(static file => file.Path).ToArray(),
        });
        using var project = TemporaryProject.Create(config, files);
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
            })
            .ToArray();
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-enum-switch", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
