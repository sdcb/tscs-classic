using System.Security.Cryptography;
using System.Text;

namespace TypeScriptCS.IncrementalObserver;

internal static class FixtureCatalog
{
    internal static string Root => Path.Combine(AppContext.BaseDirectory, "Fixtures", "DailyProject");

    internal static string SmokeSequencePath => Path.Combine(Root, "sequences", "smoke.json");

    internal static string RootFor(string fixtureName) => fixtureName switch
    {
        "DailyProject" => Root,
        "SemanticDailyProject" => Path.Combine(AppContext.BaseDirectory, "Fixtures", "SemanticDailyProject"),
        "LocalReuseDailyProject" => Path.Combine(AppContext.BaseDirectory, "Fixtures", "LocalReuseDailyProject"),
        "LocalReuseCycleProject" => Path.Combine(AppContext.BaseDirectory, "Fixtures", "LocalReuseCycleProject"),
        "LocalReuseExpandoProject" => Path.Combine(AppContext.BaseDirectory, "Fixtures", "LocalReuseExpandoProject"),
        _ => throw new ArgumentException($"Unknown checked-in fixture '{fixtureName}'.", nameof(fixtureName)),
    };

    internal static IReadOnlyList<InputFileDigest> CopyWorkspace(string destination) =>
        CopyWorkspace("DailyProject", destination);

    internal static IReadOnlyList<InputFileDigest> CopyWorkspace(string fixtureName, string destination)
    {
        var root = RootFor(fixtureName);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Checked-in fixture was not found: {root}");
        }

        Directory.CreateDirectory(destination);
        var files = new List<InputFileDigest>();
        foreach (var source in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(root, source).Replace('\\', '/');
            if (relative.StartsWith("sequences/", StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: false);
            var bytes = File.ReadAllBytes(target);
            files.Add(new InputFileDigest(relative, bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
        }

        return files;
    }

    internal static IReadOnlyList<InputFileDigest> DigestWorkspace(string root)
    {
        var files = new List<InputFileDigest>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Order(StringComparer.Ordinal))
        {
            var bytes = File.ReadAllBytes(path);
            files.Add(new InputFileDigest(
                Path.GetRelativePath(root, path).Replace('\\', '/'),
                bytes.LongLength,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
        }

        return files;
    }
}

internal static class DailyFixtureTemplates
{
    internal static string Core(string baseLabel, bool numericLabel = false) =>
        FileText($$"""
            export interface Widget {
              id: number;
              label: {{(numericLabel ? "number" : "string")}};
            }

            export const baseLabel: string = "{{baseLabel}}";

            export function readLabel(widget: Widget): string {
              return widget.label + ":" + baseLabel;
            }
            """);

    internal static string MainSource(string widgetLabel, string revision) =>
        FileText($$"""
            import { describe } from "./api";
            import { chainText } from "./chain/level1";
            import { makeCycle } from "./cycle/consumer";

            const widget = { id: 1, label: "{{widgetLabel}}" };
            const cycle = makeCycle("root");

            // revision: {{revision}}
            export const summary: string = describe(widget) + chainText() + cycle.a.name;
            """);

    internal static string ChainLevel3(bool numeric, string revision)
    {
        var type = numeric ? "number" : "string";
        var value = numeric ? "3" : $"\"leaf-{revision}\"";
        return FileText($$"""
            export interface ChainValue {
              text: {{type}};
            }

            export function leafValue(): ChainValue {
              return { text: {{value}} };
            }
            """);
    }

    internal static string CycleB(bool withTag, string revision) =>
        FileText($$"""
            import type { A } from "./a";

            export interface B {
              active: boolean;
              a: A;
            {{(withTag ? "  tag: string;\n" : string.Empty)}}  // revision: {{revision}}
            }
            """);

    internal static string Feature(bool invalidType, string revision) =>
        FileText(invalidType
            ? $$"""
              export const feature: string = 42;
              // revision: {{revision}}
              """
            : $$"""
              export const feature: string = "feature-{{revision}}";
              """);

    internal static string Recovery(string mode, string revision)
    {
        var assignment = mode switch
        {
            "syntax" => ";",
            "type" => "42",
            "clean" => $"\"ready-{revision}\"",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown recovery template mode."),
        };
        return FileText($$"""
            export const recovered: string = {{assignment}};
            // revision: {{revision}}
            """);
    }

    internal static string GeneratedFeature(int index, uint value) =>
        FileText($$"""
            export const generated{{index}}: number = {{value}};
            // generated sequence member
            """);

    internal static string Extra(string name, int value, string revision) =>
        FileText($$"""
            export const {{name}}: number = {{value}};
            // revision: {{revision}}
            """);

    private static string FileText(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
}

internal sealed class XorShift32(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    internal uint Next()
    {
        var value = _state;
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        _state = value;
        return value;
    }
}
