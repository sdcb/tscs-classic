using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Session;

internal static class SnapshotProjectCloner
{
    public static CompilerProject Clone(CompilerProject source) => new()
    {
        ConfigPath = source.ConfigPath,
        Directory = source.Directory,
        Options = CloneOptions(source.Options),
        SourceFiles = source.SourceFiles.ToArray(),
        DiagnosticRootFiles = source.DiagnosticRootFiles?.ToArray(),
        FileInclusionReasons = new Dictionary<string, string>(source.FileInclusionReasons, StringComparer.OrdinalIgnoreCase),
        TypeDirectiveFiles = new HashSet<string>(source.TypeDirectiveFiles, StringComparer.OrdinalIgnoreCase),
        ConfigDiagnostics = source.ConfigDiagnostics.Select(static diagnostic => diagnostic with { }).ToArray(),
    };

    public static CompilerProject CloneSubset(
        CompilerProject source,
        IReadOnlySet<string> includedFiles,
        StringComparer pathComparer)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(includedFiles);
        ArgumentNullException.ThrowIfNull(pathComparer);
        return new CompilerProject
        {
            ConfigPath = source.ConfigPath,
            Directory = source.Directory,
            Options = CloneOptions(source.Options),
            SourceFiles = source.SourceFiles.Where(includedFiles.Contains).ToArray(),
            DiagnosticRootFiles = source.DiagnosticRootFiles?.Where(includedFiles.Contains).ToArray(),
            FileInclusionReasons = source.FileInclusionReasons
                .Where(pair => includedFiles.Contains(pair.Key))
                .ToDictionary(static pair => pair.Key, static pair => pair.Value, pathComparer),
            TypeDirectiveFiles = new HashSet<string>(
                source.TypeDirectiveFiles.Where(includedFiles.Contains),
                StringComparer.OrdinalIgnoreCase),
            ConfigDiagnostics = source.ConfigDiagnostics.Select(static diagnostic => diagnostic with { }).ToArray(),
        };
    }

    public static CompilerOptions CloneOptions(CompilerOptions source)
    {
        var copy = new CompilerOptions
        {
            Strict = source.Strict,
            NoImplicitAny = source.NoImplicitAny,
            NoImplicitThis = source.NoImplicitThis,
            StrictNullChecks = source.StrictNullChecks,
            StrictPropertyInitialization = source.StrictPropertyInitialization,
            NoUncheckedIndexedAccess = source.NoUncheckedIndexedAccess,
            ExactOptionalPropertyTypes = source.ExactOptionalPropertyTypes,
            NoUncheckedSideEffectImports = source.NoUncheckedSideEffectImports,
            AllowUnusedLabels = source.AllowUnusedLabels,
            AllowUnreachableCode = source.AllowUnreachableCode,
            NoFallthroughCasesInSwitch = source.NoFallthroughCasesInSwitch,
            ErasableSyntaxOnly = source.ErasableSyntaxOnly,
            IsolatedModules = source.IsolatedModules,
            VerbatimModuleSyntax = source.VerbatimModuleSyntax,
            AllowSyntheticDefaultImports = source.AllowSyntheticDefaultImports,
            EsModuleInterop = source.EsModuleInterop,
            UseDefineForClassFields = source.UseDefineForClassFields,
            ExperimentalDecorators = source.ExperimentalDecorators,
            EmitDecoratorMetadata = source.EmitDecoratorMetadata,
            ResolveJsonModule = source.ResolveJsonModule,
            ResolvePackageJsonExports = source.ResolvePackageJsonExports,
            ResolvePackageJsonImports = source.ResolvePackageJsonImports,
            PreserveConstEnums = source.PreserveConstEnums,
            Composite = source.Composite,
            CustomConditions = source.CustomConditions.ToArray(),
            ModuleSuffixes = source.ModuleSuffixes.ToArray(),
            RootDirs = source.RootDirs.ToArray(),
            SkipLibCheck = source.SkipLibCheck,
            SkipDefaultLibCheck = source.SkipDefaultLibCheck,
            AllowJs = source.AllowJs,
            NoLib = source.NoLib,
            Declaration = source.Declaration,
            DeclarationMap = source.DeclarationMap,
            EmitDeclarationOnly = source.EmitDeclarationOnly,
            SourceMap = source.SourceMap,
            InlineSourceMap = source.InlineSourceMap,
            InlineSources = source.InlineSources,
            RemoveComments = source.RemoveComments,
            EmitBOM = source.EmitBOM,
            SourceRoot = source.SourceRoot,
            MapRoot = source.MapRoot,
            NewLine = source.NewLine,
            NoEmit = source.NoEmit,
            NoEmitOnError = source.NoEmitOnError,
            NoCheck = source.NoCheck,
            NoResolve = source.NoResolve,
            NoEmitHelpers = source.NoEmitHelpers,
            NoImplicitReturns = source.NoImplicitReturns,
            NoUnusedLocals = source.NoUnusedLocals,
            ImportHelpers = source.ImportHelpers,
            AllowImportingTsExtensions = source.AllowImportingTsExtensions,
            RewriteRelativeImportExtensions = source.RewriteRelativeImportExtensions,
            JsxFactory = source.JsxFactory,
            JsxFragmentFactory = source.JsxFragmentFactory,
            JsxImportSource = source.JsxImportSource,
            ReactNamespace = source.ReactNamespace,
            RootDir = source.RootDir,
            OutDir = source.OutDir,
            DeclarationDir = source.DeclarationDir,
            BaseUrl = source.BaseUrl,
            PathsBasePath = source.PathsBasePath,
            ConfigDirectory = source.ConfigDirectory,
            Paths = source.Paths.ToDictionary(
                static pair => pair.Key,
                static pair => (IReadOnlyList<string>)pair.Value.ToArray(),
                StringComparer.Ordinal),
        };

        if (source.HasExplicitTarget)
        {
            copy.Target = source.Target;
        }

        if (source.HasExplicitModule)
        {
            copy.Module = source.Module;
        }

        if (source.HasExplicitModuleResolution)
        {
            copy.ModuleResolution = source.ModuleResolution;
        }

        if (source.HasExplicitJsx)
        {
            copy.Jsx = source.Jsx;
        }

        if (source.HasExplicitLib)
        {
            copy.Lib = source.Lib.ToArray();
        }

        if (source.HasExplicitTypes)
        {
            copy.Types = source.Types.ToArray();
        }

        if (source.HasExplicitTypeRoots)
        {
            copy.TypeRoots = source.TypeRoots.ToArray();
        }

        return copy;
    }
}
