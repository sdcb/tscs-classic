using System.Text;
using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal sealed record TextEditSpec(LspRange Range, string NewText, string ResultingText);

internal sealed record ExpectedDiagnostic(
    string Path,
    string Code,
    int Severity,
    LspRange? ExactRange = null,
    int? StartLine = null,
    int? EndLine = null,
    string? MessageContains = null,
    int ExactCount = 1);

internal sealed class FixtureBundle
{
    public const string ModelRelativePath = "src/model.ts";
    public const string MainRelativePath = "src/main.ts";

    private FixtureBundle(int rapidChars)
    {
        if (rapidChars is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(rapidChars), "Rapid input character count must be between 1 and 256.");
        }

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

        BaseModel = """
        export interface User {
            id: number;
            name: string;
        }

        export const userCount: number = 2;

        export function loadUser(user: User): User {
            return user;
        }
        """;

        BaseMain = """
        import { User, userCount, loadUser } from "./model";

        const current: User = loadUser({
            id: userCount,
            name: "Ada",
        });

        const rapidCount: number = 1;
        rapidCount;
        current;
        loadUser;
        """;

        LocalBadModel = BaseModel.Replace(
            "export const userCount: number = 2;",
            "export const userCount: number = \"two\";",
            StringComparison.Ordinal);
        if (string.Equals(LocalBadModel, BaseModel, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Fixture construction failed to produce the local error model.");
        }

        ApiModel = BaseModel.Replace(
            "    name: string;\n}",
            "    name: string;\n    active: boolean;\n}",
            StringComparison.Ordinal);
        if (string.Equals(ApiModel, BaseModel, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Fixture construction failed to produce the cross-file API model.");
        }

        ApiFixedMain = BaseMain.Replace(
            "    name: \"Ada\",\n});",
            "    name: \"Ada\",\n    active: true,\n});",
            StringComparison.Ordinal);
        if (string.Equals(ApiFixedMain, BaseMain, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Fixture construction failed to produce the cross-file API main fix.");
        }

        CloseProbeMain = ApiFixedMain + "\nconst closeProbe: number = \"bad\";\ncloseProbe;\n";

        RapidCharsText = BuildRapidDigits(rapidChars);
        RapidInsertOffset = FindOccurrence(ApiFixedMain, "const rapidCount: number = 1;") +
            "const rapidCount: number = ".Length + 1;
        RapidFinalMain = ApiFixedMain.Insert(RapidInsertOffset, RapidCharsText);

        UserCountDeclarationRange = RangeOfOccurrence(ApiModel, "userCount", 0);
        UserInterfaceNameRange = RangeOfOccurrence(ApiModel, "User", 0);
        MainImportUserCountRange = RangeOfOccurrence(ApiFixedMain, "userCount", 0);
        MainUseUserCountRange = RangeOfOccurrence(ApiFixedMain, "userCount", 1);
        MainCurrentDeclarationRange = RangeOfOccurrence(ApiFixedMain, "current", 0);
        MainCurrentUseRange = RangeOfOccurrence(ApiFixedMain, "current", 1);
        LocalBadRange = RangeOfOccurrence(LocalBadModel, "userCount", 0);
        CloseProbeBadRange = RangeOfOccurrence(CloseProbeMain, "closeProbe", 0);

        var objectStart = FindOccurrence(BaseMain, "loadUser({") + "loadUser(".Length;
        var objectEnd = BaseMain.IndexOf("});", objectStart, StringComparison.Ordinal) + 1;
        CrossFileErrorRange = new LspRange(OffsetToPosition(BaseMain, objectStart), OffsetToPosition(BaseMain, objectEnd));
    }

    public static FixtureBundle Create(int rapidChars) => new(rapidChars);

    public string TsConfig { get; }
    public string BaseModel { get; }
    public string BaseMain { get; }
    public string LocalBadModel { get; }
    public string ApiModel { get; }
    public string ApiFixedMain { get; }
    public string CloseProbeMain { get; }
    public string RapidFinalMain { get; }
    public string RapidCharsText { get; }
    public int RapidInsertOffset { get; }
    public LspRange UserCountDeclarationRange { get; }
    public LspRange UserInterfaceNameRange { get; }
    public LspRange MainImportUserCountRange { get; }
    public LspRange MainUseUserCountRange { get; }
    public LspRange MainCurrentDeclarationRange { get; }
    public LspRange MainCurrentUseRange { get; }
    public LspRange LocalBadRange { get; }
    public LspRange CloseProbeBadRange { get; }
    public LspRange CrossFileErrorRange { get; }

    public ExpectedDiagnostic LocalBadExpectation => new(
        ModelRelativePath,
        "2322",
        1,
        ExactRange: LocalBadRange);

    public ExpectedDiagnostic CrossFileExpectation => new(
        MainRelativePath,
        "2741",
        1,
        ExactRange: CrossFileErrorRange,
        MessageContains: "active");

    public ExpectedDiagnostic CloseProbeExpectation => new(
        MainRelativePath,
        "2322",
        1,
        ExactRange: CloseProbeBadRange);

    public string BuildCancelHeavyMain(int fillerLines)
    {
        if (fillerLines is < 0 or > 50000)
        {
            throw new ArgumentOutOfRangeException(nameof(fillerLines), "Cancel filler line count must be between 0 and 50000.");
        }

        var builder = new StringBuilder(ApiFixedMain);
        builder.Append('\n');
        for (var index = 0; index < fillerLines; index++)
        {
            builder.Append("const cancelFiller");
            builder.Append(index);
            builder.Append(": number = ");
            builder.Append(index);
            builder.Append(";\n");
        }

        return builder.ToString();
    }

    public IReadOnlyList<LocationRecord> ExpectedUserCountReferences =>
    [
        LocationFromRange(ModelRelativePath, UserCountDeclarationRange),
        LocationFromRange(MainRelativePath, MainImportUserCountRange),
        LocationFromRange(MainRelativePath, MainUseUserCountRange),
    ];

    public IReadOnlyList<LocationRecord> ExpectedCurrentReferences =>
    [
        LocationFromRange(MainRelativePath, MainCurrentDeclarationRange),
        LocationFromRange(MainRelativePath, MainCurrentUseRange),
    ];

    public static LocationRecord LocationFromRange(string path, LspRange range) => new(
        path,
        range.Start.Line,
        range.Start.Character,
        range.End.Line,
        range.End.Character);

    public static LspRange RangeOfOccurrence(string text, string token, int occurrence)
    {
        var start = FindOccurrence(text, token, occurrence);
        return new LspRange(OffsetToPosition(text, start), OffsetToPosition(text, start + token.Length));
    }

    public static int FindOccurrence(string text, string token, int occurrence = 0)
    {
        if (occurrence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(occurrence));
        }

        var searchFrom = 0;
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

    public static TextEditSpec ComputeEdit(string oldText, string newText)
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
        return new TextEditSpec(
            new LspRange(OffsetToPosition(oldText, prefix), OffsetToPosition(oldText, oldEnd)),
            replacement,
            newText);
    }

    public void MaterializeTemplate(string destination)
    {
        var src = Path.Combine(destination, "src");
        Directory.CreateDirectory(src);
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(Path.Combine(destination, "tsconfig.json"), TsConfig, utf8NoBom);
        File.WriteAllText(Path.Combine(destination, ModelRelativePath), BaseModel, utf8NoBom);
        File.WriteAllText(Path.Combine(destination, MainRelativePath), BaseMain, utf8NoBom);
    }

    public JsonObject BuildManifest()
    {
        return new JsonObject
        {
            ["tsconfig"] = FileHashEntry("tsconfig.json", TsConfig),
            ["model"] = FileHashEntry(ModelRelativePath, BaseModel),
            ["main"] = FileHashEntry(MainRelativePath, BaseMain),
            ["rapidChars"] = RapidCharsText,
        };
    }

    private static JsonObject FileHashEntry(string relativePath, string text) => new()
    {
        ["path"] = relativePath,
        ["bytes"] = Encoding.UTF8.GetByteCount(text),
        ["sha256"] = PathTools.Sha256Text(text),
    };

    private static string BuildRapidDigits(int count)
    {
        const string alphabet = "2345678901";
        var builder = new StringBuilder(count);
        for (var index = 0; index < count; index++)
        {
            builder.Append(alphabet[index % alphabet.Length]);
        }

        return builder.ToString();
    }
}
