using TypeScriptCS.Diagnostics;

internal static class WatchCommand
{
    public static bool TryPrepare(
        CommandLineOptions commandLine,
        out string projectPath,
        out string? error)
    {
        projectPath = string.Empty;
        error = null;

        if (commandLine.Files.Count > 0)
        {
            error = FormatConflict("source files");
            return false;
        }

        if (commandLine.NoEmit.IsSpecified && commandLine.NoEmit.Value != true)
        {
            error = FormatConflict("--noEmit false/null");
            return false;
        }

        var conflict = GetUnsupportedOption(commandLine);
        if (conflict is not null)
        {
            error = FormatConflict(conflict);
            return false;
        }

        if (commandLine.Project is not null)
        {
            var projectArgument = commandLine.Project.Length == 0 ? "." : commandLine.Project;
            projectPath = Path.GetFullPath(projectArgument);
            if (!File.Exists(projectPath) && !Directory.Exists(projectPath))
            {
                error = $"error TS5058: The specified path does not exist: '{projectPath.Replace('\\', '/')}'.";
                return false;
            }

            if (Directory.Exists(projectPath) &&
                !File.Exists(Path.Combine(projectPath, "tsconfig.json")))
            {
                error = $"error TS5081: Cannot find a tsconfig.json file at the current directory: {Path.Combine(projectPath, "tsconfig.json").Replace('\\', '/')}.";
                return false;
            }
        }
        else
        {
            projectPath = FindConfigFile(Environment.CurrentDirectory) ??
                Path.Combine(Environment.CurrentDirectory, "tsconfig.json");
            if (!File.Exists(projectPath))
            {
                error = $"error TS5081: Cannot find a tsconfig.json file at the current directory: {projectPath.Replace('\\', '/')}.";
                return false;
            }
        }

        return true;
    }

    private static string FormatConflict(string option) =>
        "error TS6370: " + DiagnosticMessages.Format(6370, "--watch", option);

    // The standalone Watch host loads compiler options from tsconfig.json. Reject every CLI
    // override it cannot apply rather than silently compiling with different semantics.
    private static string? GetUnsupportedOption(CommandLineOptions commandLine)
    {
        if (commandLine.Declaration.IsSpecified) return "--declaration";
        if (commandLine.DeclarationMap.IsSpecified) return "--declarationMap";
        if (commandLine.EmitDeclarationOnly.IsSpecified) return "--emitDeclarationOnly";
        if (commandLine.SourceMap.IsSpecified) return "--sourceMap";
        if (commandLine.InlineSourceMap.IsSpecified) return "--inlineSourceMap";
        if (commandLine.InlineSources.IsSpecified) return "--inlineSources";
        if (commandLine.RemoveComments.IsSpecified) return "--removeComments";
        if (commandLine.NewLine is not null) return "--newLine";
        if (commandLine.NoEmitOnError.IsSpecified) return "--noEmitOnError";
        if (commandLine.NoCheck.IsSpecified) return "--noCheck";
        if (commandLine.NoResolve.IsSpecified) return "--noResolve";
        if (commandLine.PhaseTimings) return "--phaseTimings";
        if (commandLine.WorkMetrics) return "--workMetrics";
        if (commandLine.CheckersSpecified) return "--checkers";
        if (commandLine.NoEmitHelpers.IsSpecified) return "--noEmitHelpers";
        if (commandLine.AllowImportingTsExtensions.IsSpecified) return "--allowImportingTsExtensions";
        if (commandLine.RewriteRelativeImportExtensions.IsSpecified) return "--rewriteRelativeImportExtensions";
        if (commandLine.Strict.IsSpecified) return "--strict";
        if (commandLine.NoImplicitThis.IsSpecified) return "--noImplicitThis";
        if (commandLine.ModuleResolution is not null) return "--moduleResolution";
        if (commandLine.Composite.IsSpecified) return "--composite";
        if (commandLine.SkipLibCheck.IsSpecified) return "--skipLibCheck";
        if (commandLine.SkipDefaultLibCheck.IsSpecified) return "--skipDefaultLibCheck";
        if (commandLine.AllowJs.IsSpecified) return "--allowJs";
        if (commandLine.ResolveJsonModule.IsSpecified) return "--resolveJsonModule";
        if (commandLine.IsolatedModules.IsSpecified) return "--isolatedModules";
        if (commandLine.VerbatimModuleSyntax.IsSpecified) return "--verbatimModuleSyntax";
        if (commandLine.ExperimentalDecorators.IsSpecified) return "--experimentalDecorators";
        if (commandLine.EmitDecoratorMetadata.IsSpecified) return "--emitDecoratorMetadata";
        if (commandLine.UseDefineForClassFields.IsSpecified) return "--useDefineForClassFields";
        if (commandLine.PreserveConstEnums.IsSpecified) return "--preserveConstEnums";
        if (commandLine.NoLib.IsSpecified) return "--noLib";
        if (commandLine.StrictNullChecks.IsSpecified) return "--strictNullChecks";
        if (commandLine.StrictPropertyInitialization.IsSpecified) return "--strictPropertyInitialization";
        if (commandLine.NoUncheckedIndexedAccess.IsSpecified) return "--noUncheckedIndexedAccess";
        if (commandLine.ExactOptionalPropertyTypes.IsSpecified) return "--exactOptionalPropertyTypes";
        if (commandLine.OutDir is not null) return "--outDir";
        if (commandLine.DeclarationDir is not null) return "--declarationDir";
        if (commandLine.RootDir is not null) return "--rootDir";
        if (commandLine.Target is not null) return "--target";
        if (commandLine.Module is not null) return "--module";
        if (commandLine.Jsx is not null) return "--jsx";
        if (commandLine.JsxFactory is not null) return "--jsxFactory";
        if (commandLine.JsxFragmentFactory is not null) return "--jsxFragmentFactory";
        if (commandLine.JsxImportSource is not null) return "--jsxImportSource";
        if (commandLine.Lib is not null) return "--lib";
        return null;
    }

    private static string? FindConfigFile(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "tsconfig.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
