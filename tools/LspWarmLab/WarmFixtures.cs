using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record ExpectedDiagnosticRule(
    string RelativePath,
    string? Code,
    int? Severity,
    int ExactCount = 1,
    LspRange? ExactRange = null);

internal sealed record WarmEditSpec(LspRange Range, string NewText, string ResultingText);

internal static class WarmText
{
    public static int FindOccurrence(string text, string token, int occurrence = 0, int startIndex = 0)
    {
        if (occurrence < 0 || startIndex < 0 || startIndex > text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(occurrence));
        }

        var searchFrom = startIndex;
        for (var current = 0; current <= occurrence; current++)
        {
            var found = text.IndexOf(token, searchFrom, StringComparison.Ordinal);
            if (found < 0)
            {
                throw new InvalidOperationException($"Token '{token}' occurrence {occurrence} was not found.");
            }

            if (current == occurrence)
            {
                return found;
            }

            searchFrom = found + token.Length;
        }

        throw new InvalidOperationException("Unreachable occurrence lookup state.");
    }

    public static LspPosition OffsetToPosition(string text, int offset)
    {
        var clamped = Math.Clamp(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;
        for (var index = 0; index < clamped; index++)
        {
            if (text[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }

        return new LspPosition(line, clamped - lineStart);
    }

    public static LspRange RangeOfOccurrence(string text, string token, int occurrence = 0, int startIndex = 0)
    {
        var start = FindOccurrence(text, token, occurrence, startIndex);
        return new LspRange(OffsetToPosition(text, start), OffsetToPosition(text, start + token.Length));
    }

    public static LspPosition InteriorPosition(string text, string token, int occurrence = 0, int startIndex = 0)
    {
        var offset = FindOccurrence(text, token, occurrence, startIndex) + Math.Min(2, Math.Max(0, token.Length - 1));
        return OffsetToPosition(text, offset);
    }

    public static WarmEditSpec ComputeEdit(string oldText, string newText)
    {
        var prefix = 0;
        var maxPrefix = Math.Min(oldText.Length, newText.Length);
        while (prefix < maxPrefix && oldText[prefix] == newText[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        var maxSuffix = Math.Min(oldText.Length - prefix, newText.Length - prefix);
        while (suffix < maxSuffix &&
               oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix])
        {
            suffix++;
        }

        var oldEnd = oldText.Length - suffix;
        var replacement = newText.Substring(prefix, newText.Length - suffix - prefix);
        return new WarmEditSpec(
            new LspRange(OffsetToPosition(oldText, prefix), OffsetToPosition(oldText, oldEnd)),
            replacement,
            newText);
    }
}

internal sealed class WarmFixture
{
    public const string ProjectA = "project-a";
    public const string ProjectB = "project-b";
    public const string TsConfigA = "project-a/tsconfig.json";
    public const string ModelA = "project-a/src/model.ts";
    public const string MainA = "project-a/src/main.ts";
    public const string TsConfigB = "project-b/tsconfig.json";
    public const string CatalogB = "project-b/src/catalog.ts";
    public const string AppB = "project-b/src/app.ts";

    public WarmFixture()
    {
        TsConfig = """
        {
          "compilerOptions": {
            "strict": true,
            "noEmit": true,
            "target": "ES2022",
            "module": "ESNext",
            "moduleResolution": "Bundler",
            "lib": ["ES2022"],
            "types": []
          },
          "include": ["src/**/*.ts"]
        }
        """;

        ModelABase = """
        export interface Account {
            id: number;
            name: string;
            active: boolean;
        }

        export const fallbackAccount: Account = {
            id: 1,
            name: "Ada",
            active: true,
        };

        export function formatAccount(account: Account, prefix: string): string {
            return prefix + account.name;
        }
        """;

        ModelAMutated = """
        export interface Account {
            id: number;
            name: string;
            active: boolean;
            nickname: string;
        }

        export const fallbackAccount: Account = {
            id: 1,
            name: "Ada",
            active: true,
            nickname: "ada",
        };

        export function formatAccount(account: Account, separator: string): string {
            return separator + account.name;
        }
        """;

        MainABase = """
        import { Account, fallbackAccount, formatAccount } from "./model";

        const localTitle = "warm";
        const account: Account = {
            id: 2,
            name: "Grace",
            active: true,
        };
        const fallback: Account = fallbackAccount;
        const formatted = formatAccount(account, "user:");
        formatted;
        localTitle;
        fallback;
        account.name;
        """;

        MainAFixed = """
        import { Account, fallbackAccount, formatAccount } from "./model";

        const localTitle = "warm";
        const account: Account = {
            id: 2,
            name: "Grace",
            active: true,
            nickname: "grace",
        };
        const fallback: Account = fallbackAccount;
        const formatted = formatAccount(account, "user:");
        formatted;
        localTitle;
        fallback;
        account.name;
        """;

        MainACompletionProbe = MainAFixed.Replace(
            "account.name;",
            "account.;",
            StringComparison.Ordinal);
        if (string.Equals(MainACompletionProbe, MainAFixed, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Fixture construction failed to produce the completion probe.");
        }

        CatalogBBase = """
        export interface CatalogEntry {
            sku: string;
            price: number;
        }

        export const defaultEntry: CatalogEntry = {
            sku: "A-1",
            price: 10,
        };

        export function formatEntry(entry: CatalogEntry, locale: string): string {
            return locale + ":" + entry.sku;
        }
        """;

        CatalogBMutated = """
        export interface CatalogEntry {
            sku: string;
            price: number;
            currency: string;
        }

        export const defaultEntry: CatalogEntry = {
            sku: "A-1",
            price: 10,
            currency: "CNY",
        };

        export function formatEntry(entry: CatalogEntry, tag: string): string {
            return tag + ":" + entry.sku;
        }
        """;

        AppBBase = """
        import { CatalogEntry, defaultEntry, formatEntry } from "./catalog";

        const entry: CatalogEntry = {
            sku: "B-2",
            price: 20,
        };
        const seed: CatalogEntry = defaultEntry;
        const label = formatEntry(entry, "zh");
        label;
        seed;
        entry.sku;
        """;

        AppBFixed = """
        import { CatalogEntry, defaultEntry, formatEntry } from "./catalog";

        const entry: CatalogEntry = {
            sku: "B-2",
            price: 20,
            currency: "CNY",
        };
        const seed: CatalogEntry = defaultEntry;
        const label = formatEntry(entry, "zh");
        label;
        seed;
        entry.sku;
        """;

        DefinitionFallbackPosition = WarmText.InteriorPosition(MainABase, "fallbackAccount", 1);
        ExpectedDefinitionFallback = new LocationRecord(
            ModelA,
            WarmText.RangeOfOccurrence(ModelAMutated, "fallbackAccount").Start.Line,
            WarmText.RangeOfOccurrence(ModelAMutated, "fallbackAccount").Start.Character,
            WarmText.RangeOfOccurrence(ModelAMutated, "fallbackAccount").End.Line,
            WarmText.RangeOfOccurrence(ModelAMutated, "fallbackAccount").End.Character);

        SignatureAPosition = WarmText.OffsetToPosition(
            MainAFixed,
            WarmText.FindOccurrence(MainAFixed, "\"user:\"") + 1);
        SignatureBPosition = WarmText.OffsetToPosition(
            AppBFixed,
            WarmText.FindOccurrence(AppBFixed, "\"zh\"") + 1);
        CompletionProbePosition = WarmText.OffsetToPosition(
            MainACompletionProbe,
            WarmText.FindOccurrence(MainACompletionProbe, "account.;") + "account.".Length);
        HoverFallbackPosition = WarmText.InteriorPosition(MainABase, "fallbackAccount", 1);
        HoverFallbackRange = WarmText.RangeOfOccurrence(MainABase, "fallbackAccount", 1);
    }

    public string TsConfig { get; }
    public string ModelABase { get; }
    public string ModelAMutated { get; }
    public string MainABase { get; }
    public string MainAFixed { get; }
    public string MainACompletionProbe { get; }
    public string CatalogBBase { get; }
    public string CatalogBMutated { get; }
    public string AppBBase { get; }
    public string AppBFixed { get; }
    public LspPosition DefinitionFallbackPosition { get; }
    public LocationRecord ExpectedDefinitionFallback { get; }
    public LspPosition SignatureAPosition { get; }
    public LspPosition SignatureBPosition { get; }
    public LspPosition CompletionProbePosition { get; }
    public LspPosition HoverFallbackPosition { get; }
    public LspRange HoverFallbackRange { get; }

    public IReadOnlyDictionary<string, string> BaselineFiles => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [TsConfigA] = TsConfig,
        [ModelA] = ModelABase,
        [MainA] = MainABase,
        [TsConfigB] = TsConfig,
        [CatalogB] = CatalogBBase,
        [AppB] = AppBBase,
    };

    public void MaterializeTemplate(string destination)
    {
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        foreach (var pair in BaselineFiles)
        {
            var path = Path.Combine(destination, pair.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, pair.Value, utf8NoBom);
        }
    }

    public JsonObject BuildManifest()
    {
        var files = new JsonArray();
        foreach (var pair in BaselineFiles.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            files.Add(new JsonObject
            {
                ["path"] = pair.Key,
                ["bytes"] = Encoding.UTF8.GetByteCount(pair.Value),
                ["sha256"] = PathTools.Sha256Text(pair.Value),
            });
        }

        return new JsonObject
        {
            ["projects"] = new JsonArray(ProjectA, ProjectB),
            ["workspaceFolders"] = new JsonArray(ProjectA, ProjectB),
            ["files"] = files,
            ["unsavedOnly"] = true,
            ["completionExpectedLabels"] = new JsonArray("active", "id", "name", "nickname"),
            ["signatureExpectedA"] = "formatAccount(account: Account, separator: string): string",
            ["signatureExpectedB"] = "formatEntry(entry: CatalogEntry, tag: string): string",
        };
    }
}
