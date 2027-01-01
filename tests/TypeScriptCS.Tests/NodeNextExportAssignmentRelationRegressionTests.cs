using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class NodeNextExportAssignmentRelationRegressionTests
{
    [Fact]
    public void NodeNextNamespaceImportOfExportEqualsTypeOfImportReportsPropertyChain()
    {
        var diagnostics = Compile(
            CreateConfig(
                "node_modules/eslint-plugin-import-x/index.d.cts",
                "node_modules/eslint-plugin-import-x/lib/index.d.ts",
                "index.ts"),
            ("node_modules/eslint-plugin-import-x/package.json", """
                {
                  "name": "eslint-plugin-import-x",
                  "version": "1.0.0",
                  "main": "index.cjs"
                }
                """),
            ("node_modules/eslint-plugin-import-x/index.d.cts", """
                declare const eslintPluginImportX: typeof import("./lib/index.js");
                export = eslintPluginImportX;
                """),
            ("node_modules/eslint-plugin-import-x/lib/index.d.ts", """
                interface PluginConfig {
                  parser?: string | null;
                }
                declare const configs: {
                  'stage-0': PluginConfig;
                };
                declare const _default: {
                  configs: {
                    'stage-0': PluginConfig;
                  };
                };
                export default _default;
                export { configs };
                """),
            ("index.ts", """
                import * as pluginImportX from 'eslint-plugin-import-x';

                interface Plugin {
                  configs?: Record<string, { parser: string | null }>;
                }

                const p: Plugin = pluginImportX;
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type '{ default: { configs: { 'stage-0': PluginConfig; }; }; configs: { 'stage-0': PluginConfig; }; }' is not assignable to type 'Plugin'.\n" +
            "  Types of property 'configs' are incompatible.\n" +
            "    Type '{ 'stage-0': PluginConfig; }' is not assignable to type 'Record<string, { parser: string | null; }>'.\n" +
            "      Property ''stage-0'' is incompatible with index signature.\n" +
            "        Type 'PluginConfig' is not assignable to type '{ parser: string | null; }'.\n" +
            "          Types of property 'parser' are incompatible.\n" +
            "            Type 'string | null | undefined' is not assignable to type 'string | null'.\n" +
            "              Type 'undefined' is not assignable to type 'string | null'.",
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextNamespaceImportUsesStructuralRelationWhenShapesMatch()
    {
        var exportEqualsDiagnostics = Compile(
            CreateConfig(
                "node_modules/pkg-original/package.json",
                "node_modules/pkg-original/index.d.cts",
                "node_modules/pkg-original/lib/index.d.ts",
                "index.ts"),
            ("node_modules/pkg-original/package.json", """{"name":"pkg-original","version":"1.0.0","main":"index.cjs"}"""),
            ("node_modules/pkg-original/index.d.cts", """
                declare const exported: typeof import("./lib/index.js");
                export = exported;
                """),
            ("node_modules/pkg-original/lib/index.d.ts", """
                interface Config {
                  parser?: string | null;
                }
                declare const configs: { 'stage-0': Config };
                declare const value: { configs: { 'stage-0': Config } };
                export default value;
                export { configs };
                """),
            ("index.ts", """
                import * as plugin from 'pkg-original';
                interface LocalConfig {
                  parser?: string | null;
                }
                interface LocalPlugin {
                  configs?: Record<string, LocalConfig>;
                }
                const p: LocalPlugin = plugin;
                """));

        var esmDiagnostics = Compile(
            CreateConfig(
                "node_modules/pkg-esm/package.json",
                "node_modules/pkg-esm/index.d.ts",
                "index.ts"),
            ("node_modules/pkg-esm/package.json", """{"name":"pkg-esm","version":"1.0.0","types":"index.d.ts"}"""),
            ("node_modules/pkg-esm/index.d.ts", """
                interface Config {
                  parser?: string | null;
                }
                declare const configs: { 'stage-0': Config };
                declare const value: { configs: { 'stage-0': Config } };
                export default value;
                export { configs };
                """),
            ("index.ts", """
                import * as plugin from 'pkg-esm';
                interface LocalConfig {
                  parser?: string | null;
                }
                interface LocalPlugin {
                  configs?: Record<string, LocalConfig>;
                }
                const p: LocalPlugin = plugin;
                """));

        Assert.Empty(exportEqualsDiagnostics);
        Assert.Empty(esmDiagnostics);
    }

    [Fact]
    public void NodeNextNamespaceImportOfDirectExportEqualsUsesRightHandSideShape()
    {
        var diagnostics = Compile(
            CreateConfig(
                "node_modules/pkg-direct/package.json",
                "node_modules/pkg-direct/index.d.cts",
                "index.ts"),
            ("node_modules/pkg-direct/package.json", """{"name":"pkg-direct","version":"1.0.0","main":"index.cjs"}"""),
            ("node_modules/pkg-direct/index.d.cts", """
                declare const exported: {
                  configs: {
                    'stage-0': {
                      parser?: string | null;
                    };
                  };
                };
                export = exported;
                """),
            ("index.ts", """
                import * as plugin from 'pkg-direct';
                interface LocalPlugin {
                  configs?: Record<string, { parser: string | null }>;
                }
                const p: LocalPlugin = plugin;
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type '{ configs: { 'stage-0': { parser?: string | null | undefined; }; }; }' is not assignable to type 'LocalPlugin'.\n" +
            "  Types of property 'configs' are incompatible.\n" +
            "    Type '{ 'stage-0': { parser?: string | null | undefined; }; }' is not assignable to type 'Record<string, { parser: string | null; }>'.\n" +
            "      Property ''stage-0'' is incompatible with index signature.\n" +
            "        Type '{ parser?: string | null | undefined; }' is not assignable to type '{ parser: string | null; }'.\n" +
            "          Types of property 'parser' are incompatible.\n" +
            "            Type 'string | null | undefined' is not assignable to type 'string | null'.\n" +
            "              Type 'undefined' is not assignable to type 'string | null'.",
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextTypeOfImportResolvesExportEqualsValueType()
    {
        var diagnostics = CompileOriginalPackageProject("""
            declare const plugin: typeof import('pkg-original');
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            const p: LocalPlugin = plugin;
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type 'typeof import(\"<ROOT>/node_modules/pkg-original/lib/index\")' is not assignable to type 'LocalPlugin'.\n" +
            PropertyChain,
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextImportEqualsResolvesExportEqualsValueType()
    {
        var diagnostics = CompileOriginalPackageProject("""
            import plugin = require('pkg-original');
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            const p: LocalPlugin = plugin;
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type 'typeof import(\"<ROOT>/node_modules/pkg-original/lib/index\")' is not assignable to type 'LocalPlugin'.\n" +
            PropertyChain,
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextTypeOfImportQualifierLooksUpPropertyOfExportEqualsValue()
    {
        var diagnostics = CompileOriginalPackageProject("""
            declare const plugin: typeof import('pkg-original').default;
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            const p: LocalPlugin = plugin;
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type '{ configs: { 'stage-0': PluginConfig; }; }' is not assignable to type 'LocalPlugin'.\n" +
            PropertyChain,
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsNamespaceMemberAccessUsesExportEqualsValue()
    {
        var diagnostics = CompileOriginalPackageProject("""
            import * as plugin from 'pkg-original';
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            const p: LocalPlugin = { configs: plugin.configs };
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type '{ 'stage-0': PluginConfig; }' is not assignable to type 'Record<string, { parser: string | null; }>'.\n" +
            "  Property ''stage-0'' is incompatible with index signature.\n" +
            "    Type 'PluginConfig' is not assignable to type '{ parser: string | null; }'.\n" +
            "      Types of property 'parser' are incompatible.\n" +
            "        Type 'string | null | undefined' is not assignable to type 'string | null'.\n" +
            "          Type 'undefined' is not assignable to type 'string | null'.",
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextPlainEsmNamespaceKeepsModuleIdentityAndPropertyDiagnostics()
    {
        const string packageJson = """{"name":"pkg-esm","version":"1.0.0","types":"index.d.ts"}""";
        const string declarations = """
            interface PluginConfig {
              parser?: string | null;
            }
            export declare const configs: {
              'stage-0': PluginConfig;
            };
            declare const value: {
              configs: {
                'stage-0': PluginConfig;
              };
            };
            export default value;
            """;
        const string commonInterface = """
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            """;

        var namespaceDiagnostics = Compile(
            CreateConfig("node_modules/pkg-esm/package.json", "node_modules/pkg-esm/index.d.ts", "index.ts"),
            ("node_modules/pkg-esm/package.json", packageJson),
            ("node_modules/pkg-esm/index.d.ts", declarations),
            ("index.ts", "import * as plugin from 'pkg-esm';\n" + commonInterface + "\nconst p: LocalPlugin = plugin;\n"));
        var namespaceDiagnostic = Assert.Single(namespaceDiagnostics);
        Assert.Equal(2322, namespaceDiagnostic.Code);
        Assert.Equal(
            "Type 'typeof import(\"<ROOT>/node_modules/pkg-esm/index\")' is not assignable to type 'LocalPlugin'.\n" +
            PropertyChain,
            namespaceDiagnostic.Message);

        var typeofDiagnostics = Compile(
            CreateConfig("node_modules/pkg-esm/package.json", "node_modules/pkg-esm/index.d.ts", "index.ts"),
            ("node_modules/pkg-esm/package.json", packageJson),
            ("node_modules/pkg-esm/index.d.ts", declarations),
            ("index.ts", "declare const plugin: typeof import('pkg-esm');\n" + commonInterface + "\nconst p: LocalPlugin = plugin;\n"));
        var typeofDiagnostic = Assert.Single(typeofDiagnostics);
        Assert.Equal(namespaceDiagnostic.Message, typeofDiagnostic.Message);

        var memberDiagnostics = Compile(
            CreateConfig("node_modules/pkg-esm/package.json", "node_modules/pkg-esm/index.d.ts", "index.ts"),
            ("node_modules/pkg-esm/package.json", packageJson),
            ("node_modules/pkg-esm/index.d.ts", declarations),
            ("index.ts", "import * as plugin from 'pkg-esm';\n" + commonInterface + "\nconst p: LocalPlugin = { configs: plugin.configs };\n"));
        var memberDiagnostic = Assert.Single(memberDiagnostics);
        Assert.Equal(2322, memberDiagnostic.Code);
        Assert.Equal(
            "Type '{ 'stage-0': PluginConfig; }' is not assignable to type 'Record<string, { parser: string | null; }>'.\n" +
            "  Property ''stage-0'' is incompatible with index signature.\n" +
            "    Type 'PluginConfig' is not assignable to type '{ parser: string | null; }'.\n" +
            "      Types of property 'parser' are incompatible.\n" +
            "        Type 'string | null | undefined' is not assignable to type 'string | null'.\n" +
            "          Type 'undefined' is not assignable to type 'string | null'.",
            memberDiagnostic.Message);
    }

    [Fact]
    public void NodeNextPlainEsmTypeOfImportQualifierKeepsExistingDiagnostic()
    {
        var diagnostics = Compile(
            CreateConfig("node_modules/pkg-esm/package.json", "node_modules/pkg-esm/index.d.ts", "index.ts"),
            ("node_modules/pkg-esm/package.json", """{"name":"pkg-esm","version":"1.0.0","types":"index.d.ts"}"""),
            ("node_modules/pkg-esm/index.d.ts", """
                interface PluginConfig {
                  parser?: string | null;
                }
                declare const value: {
                  configs: {
                    'stage-0': PluginConfig;
                  };
                };
                export default value;
                """),
            ("index.ts", """
                declare const plugin: typeof import('pkg-esm').default;
                interface LocalPlugin {
                  configs?: Record<string, { parser: string | null }>;
                }
                const p: LocalPlugin = plugin;
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type '{ configs: { 'stage-0': PluginConfig; }; }' is not assignable to type 'LocalPlugin'.\n" +
            PropertyChain,
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsSyntheticDefaultOverridesOrdinaryRequiredDefault()
    {
        var memberDiagnostics = CompileSinglePackage(
            "pkg-default",
            """
            declare const pkg: { default: number };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-default';
            const bad: number = ns.default;
            """);
        var memberDiagnostic = Assert.Single(memberDiagnostics);
        Assert.Equal(2322, memberDiagnostic.Code);
        Assert.Equal(
            "Type '{ default: number; }' is not assignable to type 'number'.",
            memberDiagnostic.Message);

        var wrapperDiagnostics = CompileSinglePackage(
            "pkg-default",
            """
            declare const pkg: { default: number };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-default';
            const bad: number = ns;
            """);
        var wrapperDiagnostic = Assert.Single(wrapperDiagnostics);
        Assert.Equal(2322, wrapperDiagnostic.Code);
        Assert.Equal(
            "Type '{ default: { default: number; }; }' is not assignable to type 'number'.",
            wrapperDiagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsSyntheticDefaultKeepsOptionalOrderAndAliasDisplay()
    {
        var optionalDiagnostics = CompileSinglePackage(
            "pkg-optional",
            """
            declare const pkg: { default?: number };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-optional';
            const bad: number = ns.default;
            """);
        Assert.Equal(
            "Type '{ default?: number | undefined; }' is not assignable to type 'number'.",
            Assert.Single(optionalDiagnostics).Message);

        var orderDiagnostics = CompileSinglePackage(
            "pkg-order",
            """
            declare const pkg: { x: string; default: number };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-order';
            const bad: number = ns;
            """);
        Assert.Equal(
            "Type '{ x: string; default: { x: string; default: number; }; }' is not assignable to type 'number'.",
            Assert.Single(orderDiagnostics).Message);

        var aliasDiagnostics = CompileSinglePackage(
            "pkg-alias",
            """
            type Payload = { default: number; x: string };
            declare const pkg: Payload;
            export = pkg;
            """,
            """
            import * as ns from 'pkg-alias';
            const bad: number = ns;
            """);
        var aliasDiagnostic = Assert.Single(aliasDiagnostics);
        Assert.Equal(2322, aliasDiagnostic.Code);
        Assert.Equal(
            "Type '{ x: string; default: Payload; }' is not assignable to type 'number'.",
            aliasDiagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsSyntheticDefaultAppliesAcrossAliasChainAndEsmConsumer()
    {
        var esmDiagnostics = CompileSinglePackage(
            "pkg-default",
            """
            declare const pkg: { default: number };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-default';
            const bad: number = ns.default;
            """,
            "index.mts");
        Assert.Equal(
            "Type '{ default: number; }' is not assignable to type 'number'.",
            Assert.Single(esmDiagnostics).Message);

        var chainDiagnostics = CompileSinglePackage(
            "pkg-chain",
            """
            import inner = require('./inner.cjs');
            export = inner;
            """,
            """
            import * as ns from 'pkg-chain';
            const bad: number = ns.default;
            """,
            "index.ts",
            ("node_modules/pkg-chain/inner.d.cts", """
                declare const inner: { default: number };
                export = inner;
                """));
        Assert.Equal(
            "Type '{ default: number; }' is not assignable to type 'number'.",
            Assert.Single(chainDiagnostics).Message);
    }

    [Fact]
    public void NodeNextExportEqualsModuleNamespaceDefaultDependsOnConsumerContext()
    {
        const string entry = """
            declare const plugin: typeof import("./lib/index.js");
            export = plugin;
            """;
        const string lib = """
            interface PluginConfig {
              parser?: string | null;
            }
            declare const configs: { 'stage-0': PluginConfig };
            declare const value: { configs: { 'stage-0': PluginConfig } };
            export default value;
            export { configs };
            """;
        const string common = """
            interface LocalPlugin {
              configs?: Record<string, { parser: string | null }>;
            }
            """;

        var cjsDefaultDiagnostics = CompileSinglePackage(
            "pkg-plugin",
            entry,
            "import * as ns from 'pkg-plugin';\nconst bad: number = ns.default;\n",
            "index.ts",
            ("node_modules/pkg-plugin/lib/index.d.ts", lib));
        Assert.Equal(
            "Type '{ configs: { 'stage-0': PluginConfig; }; }' is not assignable to type 'number'.",
            Assert.Single(cjsDefaultDiagnostics).Message);

        var esmDefaultDiagnostics = CompileSinglePackage(
            "pkg-plugin",
            entry,
            "import * as ns from 'pkg-plugin';\nconst bad: number = ns.default;\n",
            "index.mts",
            ("node_modules/pkg-plugin/lib/index.d.ts", lib));
        Assert.Equal(
            "Type 'typeof import(\"<ROOT>/node_modules/pkg-plugin/lib/index\")' is not assignable to type 'number'.",
            Assert.Single(esmDefaultDiagnostics).Message);

        var esmWrapperDiagnostics = CompileSinglePackage(
            "pkg-plugin",
            entry,
            "import * as ns from 'pkg-plugin';\nconst bad: number = ns;\n",
            "index.mts",
            ("node_modules/pkg-plugin/lib/index.d.ts", lib));
        Assert.Equal(
            "Type '{ configs: { 'stage-0': PluginConfig; }; default: typeof import(\"<ROOT>/node_modules/pkg-plugin/lib/index\"); }' is not assignable to type 'number'.",
            Assert.Single(esmWrapperDiagnostics).Message);

        var cjsAssignmentDiagnostics = CompileSinglePackage(
            "pkg-plugin",
            entry,
            "import * as ns from 'pkg-plugin';\n" + common + "\nconst bad: LocalPlugin = ns;\n",
            "index.ts",
            ("node_modules/pkg-plugin/lib/index.d.ts", lib));
        Assert.Equal(2322, Assert.Single(cjsAssignmentDiagnostics).Code);
    }

    [Fact]
    public void NodeNextExportEqualsCallableIntersectionUsesSyntheticDefaultWrapper()
    {
        const string declaration = """
            declare const pkg: (() => void) & { default: number };
            export = pkg;
            """;
        var memberDiagnostics = CompileSinglePackage(
            "pkg-fn",
            declaration,
            """
            import * as ns from 'pkg-fn';
            const bad: number = ns.default;
            """);
        var memberDiagnostic = Assert.Single(memberDiagnostics);
        Assert.Equal(2322, memberDiagnostic.Code);
        Assert.Contains("& { default: number; }", memberDiagnostic.Message, StringComparison.Ordinal);

        var wrapperDiagnostics = CompileSinglePackage(
            "pkg-fn",
            declaration,
            """
            import * as ns from 'pkg-fn';
            const bad: number = ns;
            """);
        var wrapperDiagnostic = Assert.Single(wrapperDiagnostics);
        Assert.Equal(2322, wrapperDiagnostic.Code);
        Assert.Contains("Type '{ default:", wrapperDiagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeNextExportEqualsPositivePathsKeepDirectValueAndNoDefaultShape()
    {
        const string declaration = """
            declare const pkg: { default: number };
            export = pkg;
            """;
        var importEqualsDiagnostics = CompileSinglePackage(
            "pkg-default",
            declaration,
            """
            import ns = require('pkg-default');
            const ok: number = ns.default;
            """);
        Assert.Empty(importEqualsDiagnostics);

        var typeofDiagnostics = CompileSinglePackage(
            "pkg-default",
            declaration,
            """
            declare const ns: typeof import('pkg-default');
            const ok: number = ns.default;
            """);
        Assert.Empty(typeofDiagnostics);

        var qualifierDiagnostics = CompileSinglePackage(
            "pkg-default",
            declaration,
            """
            declare const value: typeof import('pkg-default').default;
            const ok: number = value;
            """);
        Assert.Empty(qualifierDiagnostics);

        var defaultImportDiagnostics = CompileSinglePackage(
            "pkg-default",
            declaration,
            """
            import ns from 'pkg-default';
            const ok: number = ns.default;
            """);
        Assert.Empty(defaultImportDiagnostics);

        var plainDiagnostics = CompileSinglePackage(
            "pkg-plain",
            """
            declare const pkg: { x: string };
            export = pkg;
            """,
            """
            import * as ns from 'pkg-plain';
            const ok: string = ns.x;
            const bad: number = ns.default;
            """);
        var plainDiagnostic = Assert.Single(plainDiagnostics);
        Assert.Equal(2339, plainDiagnostic.Code);
        Assert.Equal(
            "Property 'default' does not exist on type '{ x: string; }'.",
            plainDiagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsAnyNamespaceKeepsCallableConstructableAndAssignableAny()
    {
        const string declaration = """
            declare const pkg: any;
            export = pkg;
            """;
        var cjsDiagnostics = CompileSinglePackage(
            "pkg-any",
            declaration,
            """
            import * as ns from 'pkg-any';
            const x: string = ns.x;
            const result: number = ns("ok");
            const made = new ns();
            const fn: (value: string) => number = ns;
            const n: number = ns;
            """);
        Assert.Empty(cjsDiagnostics);

        var importEqualsDiagnostics = CompileSinglePackage(
            "pkg-any",
            declaration,
            """
            import ns = require('pkg-any');
            const x: string = ns.x;
            const result: number = ns("ok");
            const made = new ns();
            const n: number = ns;
            """);
        Assert.Empty(importEqualsDiagnostics);

        var typeofDiagnostics = CompileSinglePackage(
            "pkg-any",
            declaration,
            """
            declare const ns: typeof import('pkg-any');
            const x: string = ns.x;
            const result: number = ns("ok");
            const made = new ns();
            const n: number = ns;
            """);
        Assert.Empty(typeofDiagnostics);

        var defaultImportDiagnostics = CompileSinglePackage(
            "pkg-any",
            declaration,
            """
            import ns from 'pkg-any';
            const x: string = ns.x;
            const result: number = ns("ok");
            const made = new ns();
            const n: number = ns;
            """);
        Assert.Empty(defaultImportDiagnostics);
    }

    [Fact]
    public void NodeNextExportEqualsAnyEsmNamespaceStillUsesSyntheticDefaultWrapper()
    {
        var diagnostics = CompileSinglePackage(
            "pkg-any",
            """
            declare const pkg: any;
            export = pkg;
            """,
            """
            import * as ns from 'pkg-any';
            const result: number = ns("ok");
            """,
            "index.mts");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2349, diagnostic.Code);
        Assert.Equal(
            "This expression is not callable.\n" +
            "  Type '{ default: any; }' has no call signatures.",
            diagnostic.Message);
    }

    [Fact]
    public void NodeNextExportEqualsUnknownAndErrorTypesKeepExistingBehavior()
    {
        var unknownDiagnostics = CompileSinglePackage(
            "pkg-unknown",
            """
            declare const pkg: unknown;
            export = pkg;
            """,
            """
            import * as ns from 'pkg-unknown';
            type Whole = typeof ns;
            const u: unknown = ns;
            const bad: number = ns;
            """);
        var unknownDiagnostic = Assert.Single(unknownDiagnostics);
        Assert.Equal(2322, unknownDiagnostic.Code);
        Assert.Equal(
            "Type 'unknown' is not assignable to type 'number'.",
            unknownDiagnostic.Message);

        var missingDiagnostics = CompileSinglePackage(
            "pkg-missing",
            """
            declare const pkg: MissingName;
            export = pkg;
            """,
            """
            import * as ns from 'pkg-missing';
            const result: number = ns("ok");
            """);
        var missingDiagnostic = Assert.Single(missingDiagnostics);
        Assert.Equal(2304, missingDiagnostic.Code);
        Assert.Equal("Cannot find name 'MissingName'.", missingDiagnostic.Message);
    }

    private const string PropertyChain =
        "  Types of property 'configs' are incompatible.\n" +
        "    Type '{ 'stage-0': PluginConfig; }' is not assignable to type 'Record<string, { parser: string | null; }>'.\n" +
        "      Property ''stage-0'' is incompatible with index signature.\n" +
        "        Type 'PluginConfig' is not assignable to type '{ parser: string | null; }'.\n" +
        "          Types of property 'parser' are incompatible.\n" +
        "            Type 'string | null | undefined' is not assignable to type 'string | null'.\n" +
        "              Type 'undefined' is not assignable to type 'string | null'.";

    private static (int Code, string Message)[] CompileOriginalPackageProject(string indexSource)
    {
        return Compile(
            CreateConfig(
                "node_modules/pkg-original/index.d.cts",
                "node_modules/pkg-original/lib/index.d.ts",
                "index.ts"),
            ("node_modules/pkg-original/package.json", """
                {
                  "name": "pkg-original",
                  "version": "1.0.0",
                  "main": "index.cjs"
                }
                """),
            ("node_modules/pkg-original/index.d.cts", """
                declare const plugin: typeof import("./lib/index.js");
                export = plugin;
                """),
            ("node_modules/pkg-original/lib/index.d.ts", """
                interface PluginConfig {
                  parser?: string | null;
                }
                declare const configs: {
                  'stage-0': PluginConfig;
                };
                declare const value: {
                  configs: {
                    'stage-0': PluginConfig;
                  };
                };
                export default value;
                export { configs };
                """),
            ("index.ts", indexSource));
    }

    private static (int Code, string Message)[] CompileSinglePackage(
        string packageName,
        string entryDeclaration,
        string indexSource,
        string indexFile = "index.ts",
        params (string Path, string Content)[] additionalFiles)
    {
        var files = new List<(string Path, string Content)>
        {
            ($"node_modules/{packageName}/package.json",
                $$"""{"name":"{{packageName}}","version":"1.0.0","main":"index.cjs"}"""),
            ($"node_modules/{packageName}/index.d.cts", entryDeclaration),
            (indexFile, indexSource),
        };
        files.AddRange(additionalFiles);
        var configFiles = files
            .Where(static file => !file.Path.EndsWith("/package.json", StringComparison.Ordinal))
            .Select(static file => file.Path)
            .ToArray();
        return Compile(
            CreateConfig(configFiles),
            files.ToArray());
    }

    private static string CreateConfig(params string[] files)
    {
        var fileList = string.Join(", ", files.Select(static file => $"\"{file}\""));
        return $$"""
            {
              "compilerOptions": {
                "target": "es2015",
                "module": "nodenext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true,
                "skipDefaultLibCheck": true
              },
              "files": [{{fileList}}]
            }
            """;
    }

    private static (int Code, string Message)[] Compile(
        string config,
        params (string Path, string Content)[] files)
    {
        using var project = TemporaryProject.Create(config, files);
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        var normalizedRoot = project.Directory.Replace('\\', '/');
        return result.Diagnostics
            .Select(static diagnostic => (diagnostic.Code, diagnostic.Message))
            .Select(diagnostic => (
                diagnostic.Code,
                diagnostic.Message.Replace(normalizedRoot, "<ROOT>", StringComparison.Ordinal)))
            .ToArray();
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-nodenext-export-assignment", Guid.NewGuid().ToString("N"));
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

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
