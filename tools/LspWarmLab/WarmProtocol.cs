using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record WarmDiagnosticRecord(
    string Path,
    DiagnosticSignature Signature,
    string Message,
    string? Source,
    JsonObject FullDiagnostic);

internal sealed record WarmDiagnosticBatch(
    Dictionary<string, List<WarmDiagnosticRecord>> ByPath,
    JsonObject Canonical,
    JsonObject Raw);

internal sealed record WarmDiagnosticEvaluation(bool Passed, List<string> Checks, string? Error);

internal static class DiagnosticCorrelation
{
    public static bool IsFreshPush(long sequence, int? version, int expectedVersion, long afterSequence) =>
        sequence > afterSequence && version == expectedVersion;

    public static (bool Valid, JsonArray? Items, string? Error) ValidatePullReport(JsonNode? result)
    {
        if (result is not JsonObject report)
        {
            return (false, null, "pull diagnostic result is not an object");
        }

        var kind = JsonDefaults.GetString(report["kind"]);
        if (!string.Equals(kind, "full", StringComparison.Ordinal))
        {
            return (false, null, $"pull diagnostic kind is '{kind}', expected fresh 'full' (unchanged reports are rejected)");
        }

        if (report["items"] is not JsonArray items)
        {
            return (false, null, "pull diagnostic full report is missing items");
        }

        return (true, items, null);
    }
}

internal static class WarmProtocol
{
    private static readonly JsonSerializerOptions CompactOptions = JsonDefaults.CompactSerializerOptions;

    public static List<WarmDiagnosticRecord> ParseDiagnostics(
        JsonNode? diagnosticsNode,
        string uri,
        string workspaceRoot)
    {
        var relativePath = PathTools.RelativeUri(uri, workspaceRoot);
        var records = new List<WarmDiagnosticRecord>();
        if (diagnosticsNode is not JsonArray diagnostics)
        {
            return records;
        }

        foreach (var node in diagnostics)
        {
            if (node is not JsonObject diagnostic)
            {
                continue;
            }

            if (diagnostic["range"] is null)
            {
                continue;
            }

            var range = PathTools.ParseRange(diagnostic["range"]);
            var severity = JsonDefaults.GetInt(diagnostic["severity"]) ?? 1;
            var code = JsonDefaults.CodeToString(diagnostic["code"]);
            var message = JsonDefaults.GetString(diagnostic["message"]);
            var source = diagnostic.TryGetPropertyValue("source", out var sourceNode) && sourceNode is not null
                ? JsonDefaults.GetString(sourceNode)
                : null;
            var signature = new DiagnosticSignature(
                relativePath,
                range.Start.Line,
                range.Start.Character,
                range.End.Line,
                range.End.Character,
                severity,
                code);
            var fullDiagnostic = diagnostic.DeepClone() as JsonObject ?? new JsonObject();
            fullDiagnostic["path"] = relativePath;
            records.Add(new WarmDiagnosticRecord(relativePath, signature, message, source, fullDiagnostic));
        }

        records.Sort(CompareDiagnostics);
        return records;
    }

    public static JsonArray DiagnosticSignaturesNode(IEnumerable<WarmDiagnosticRecord> diagnostics)
    {
        var array = new JsonArray();
        foreach (var diagnostic in diagnostics)
        {
            var signature = diagnostic.Signature;
            array.Add(new JsonObject
            {
                ["path"] = signature.Path,
                ["severity"] = signature.Severity,
                ["code"] = signature.Code,
                ["startLine"] = signature.StartLine,
                ["startCharacter"] = signature.StartCharacter,
                ["endLine"] = signature.EndLine,
                ["endCharacter"] = signature.EndCharacter,
            });
        }

        return array;
    }

    public static JsonObject BuildBatchCanonical(
        IReadOnlyDictionary<string, List<WarmDiagnosticRecord>> byPath,
        IEnumerable<string> observedPaths)
    {
        var result = new JsonObject();
        foreach (var path in observedPaths.Distinct(StringComparer.Ordinal).OrderBy(static path => path, StringComparer.Ordinal))
        {
            result[path] = byPath.TryGetValue(path, out var diagnostics)
                ? DiagnosticSignaturesNode(diagnostics)
                : new JsonArray();
        }

        return result;
    }

    public static JsonObject BuildBatchFullCanonical(
        IReadOnlyDictionary<string, List<WarmDiagnosticRecord>> byPath,
        IEnumerable<string> observedPaths)
    {
        var result = new JsonObject();
        foreach (var path in observedPaths.Distinct(StringComparer.Ordinal).OrderBy(static path => path, StringComparer.Ordinal))
        {
            var items = new JsonArray();
            if (byPath.TryGetValue(path, out var diagnostics))
            {
                foreach (var diagnostic in diagnostics)
                {
                    items.Add(diagnostic.FullDiagnostic.DeepClone());
                }
            }

            result[path] = items;
        }

        return result;
    }

    public static WarmDiagnosticEvaluation EvaluateDiagnostics(
        IReadOnlyDictionary<string, List<WarmDiagnosticRecord>> byPath,
        IReadOnlyList<string> openDocumentPaths,
        IReadOnlyList<ExpectedDiagnosticRule> expectations)
    {
        var checks = new List<string>();
        var errors = new List<string>();
        var expectationMap = expectations.ToDictionary(static rule => rule.RelativePath, StringComparer.Ordinal);
        var paths = openDocumentPaths
            .Concat(expectationMap.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static path => path, StringComparer.Ordinal);

        foreach (var path in paths)
        {
            byPath.TryGetValue(path, out var diagnostics);
            diagnostics ??= [];
            if (!expectationMap.TryGetValue(path, out var rule))
            {
                if (diagnostics.Count == 0)
                {
                    checks.Add($"{path}: clean");
                }
                else
                {
                    var codes = string.Join(',', diagnostics.Select(static item => item.Signature.Code));
                    errors.Add($"{path}: expected clean, got {diagnostics.Count} diagnostic(s) [{codes}]");
                }

                continue;
            }

            if (diagnostics.Count != rule.ExactCount)
            {
                errors.Add($"{path}: expected {rule.ExactCount} diagnostic(s), got {diagnostics.Count}");
                continue;
            }

            var pathOk = true;
            foreach (var diagnostic in diagnostics)
            {
                if (rule.Code is not null && !string.Equals(diagnostic.Signature.Code, rule.Code, StringComparison.Ordinal))
                {
                    errors.Add($"{path}: expected code {rule.Code}, got {diagnostic.Signature.Code}");
                    pathOk = false;
                }

                if (rule.Severity.HasValue && diagnostic.Signature.Severity != rule.Severity.Value)
                {
                    errors.Add($"{path}: expected severity {rule.Severity.Value}, got {diagnostic.Signature.Severity}");
                    pathOk = false;
                }

                if (rule.ExactRange is not null)
                {
                    var actualRange = new LspRange(
                        new LspPosition(diagnostic.Signature.StartLine, diagnostic.Signature.StartCharacter),
                        new LspPosition(diagnostic.Signature.EndLine, diagnostic.Signature.EndCharacter));
                    if (!Equals(actualRange, rule.ExactRange))
                    {
                        errors.Add($"{path}: diagnostic range {FormatRange(actualRange)} differs from {FormatRange(rule.ExactRange)}");
                        pathOk = false;
                    }
                }
            }

            if (pathOk)
            {
                var codeText = rule.Code ?? "any-error";
                checks.Add($"{path}: {rule.ExactCount} diagnostic(s), code={codeText}");
            }
        }

        return new WarmDiagnosticEvaluation(errors.Count == 0, checks, errors.Count == 0 ? null : string.Join("; ", errors));
    }

    public static JsonObject ParseCompletion(
        JsonNode? result,
        IReadOnlyList<string> expectedLabels,
        LspPosition cursor)
    {
        JsonArray? items = result switch
        {
            JsonArray array => array,
            JsonObject obj when obj["items"] is JsonArray nested => nested,
            _ => null,
        };

        var canonicalItems = new List<JsonObject>();
        var labels = new List<string>();
        if (items is not null)
        {
            foreach (var node in items)
            {
                if (node is not JsonObject item)
                {
                    continue;
                }

                var label = JsonDefaults.GetString(item["label"]);
                if (label.Length == 0)
                {
                    continue;
                }

                labels.Add(label);
                var editText = ExtractCompletionEditText(item, label);
                var range = ExtractCompletionRange(item);
                var editPlacement = range is null ||
                    (range.Start == cursor && range.End == cursor)
                    ? "cursor-insert"
                    : FormatRange(range);
                var canonicalItem = new JsonObject
                {
                    ["label"] = label,
                    ["kind"] = NormalizeCompletionKind(JsonDefaults.GetInt(item["kind"])),
                    ["editText"] = editText,
                    ["editPlacement"] = editPlacement,
                };
                canonicalItems.Add(canonicalItem);
            }
        }

        var sortedItems = canonicalItems
            .OrderBy(node => JsonDefaults.GetString(node["label"]), StringComparer.Ordinal)
            .Select(node => node.DeepClone())
            .ToArray();
        var resultItems = new JsonArray();
        foreach (var node in sortedItems)
        {
            resultItems.Add(node);
        }

        var isIncomplete = result is JsonObject completionObject &&
            completionObject["isIncomplete"] is JsonValue incompleteValue &&
            incompleteValue.TryGetValue<bool>(out var incomplete)
            ? incomplete
            : false;
        var sortedLabels = labels.OrderBy(static label => label, StringComparer.Ordinal).ToArray();
        var expected = expectedLabels.OrderBy(static label => label, StringComparer.Ordinal).ToArray();
        var missing = expected.Except(sortedLabels, StringComparer.Ordinal).ToArray();
        var unexpected = sortedLabels.Except(expected, StringComparer.Ordinal).ToArray();
        return new JsonObject
        {
            ["kind"] = "completion",
            ["isIncomplete"] = isIncomplete,
            ["itemCount"] = labels.Count,
            ["labels"] = new JsonArray(sortedLabels.Select(static label => (JsonNode?)JsonValue.Create(label)).ToArray()),
            ["expectedLabels"] = new JsonArray(expected.Select(static label => (JsonNode?)JsonValue.Create(label)).ToArray()),
            ["missingLabels"] = new JsonArray(missing.Select(static label => (JsonNode?)JsonValue.Create(label)).ToArray()),
            ["unexpectedLabels"] = new JsonArray(unexpected.Select(static label => (JsonNode?)JsonValue.Create(label)).ToArray()),
            ["items"] = resultItems,
        };
    }

    public static JsonObject ParseSignatureHelp(JsonNode? result)
    {
        if (result is not JsonObject signatureResult)
        {
            return new JsonObject
            {
                ["kind"] = "signatureHelp",
                ["present"] = false,
                ["activeSignature"] = null,
                ["activeParameter"] = null,
                ["signatures"] = new JsonArray(),
            };
        }

        var activeSignature = JsonDefaults.GetInt(signatureResult["activeSignature"]) ?? 0;
        int? topActiveParameter = JsonDefaults.GetInt(signatureResult["activeParameter"]);
        var signatures = new JsonArray();
        if (signatureResult["signatures"] is JsonArray rawSignatures)
        {
            foreach (var node in rawSignatures)
            {
                if (node is not JsonObject signature)
                {
                    continue;
                }

                var label = NormalizeWhitespace(JsonDefaults.GetString(signature["label"]));
                var parameterNames = new JsonArray();
                var parameterCount = 0;
                if (signature["parameters"] is JsonArray rawParameters)
                {
                    foreach (var parameterNode in rawParameters)
                    {
                        if (parameterNode is JsonObject parameter)
                        {
                            parameterNames.Add(NormalizeParameterName(NormalizeParameterLabelText(parameter["label"], label)));
                            parameterCount++;
                        }
                    }
                }

                var canonicalSignature = new JsonObject
                {
                    ["name"] = ExtractSignatureName(label),
                    ["parameterNames"] = parameterNames,
                    ["parameterCount"] = parameterCount,
                };
                var activeParameter = JsonDefaults.GetInt(signature["activeParameter"]) ?? topActiveParameter;
                if (activeParameter.HasValue)
                {
                    canonicalSignature["activeParameter"] = activeParameter.Value;
                }

                signatures.Add(canonicalSignature);
            }
        }

        return new JsonObject
        {
            ["kind"] = "signatureHelp",
            ["present"] = true,
            ["activeSignature"] = activeSignature,
            ["activeParameter"] = topActiveParameter,
            ["signatures"] = signatures,
        };
    }

    public static List<LocationRecord> ParseLocations(JsonNode? result, string workspaceRoot)
    {
        var locations = new List<LocationRecord>();
        if (result is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonObject obj)
                {
                    var location = ParseLocation(obj, workspaceRoot);
                    if (location is not null)
                    {
                        locations.Add(location);
                    }
                }
            }
        }
        else if (result is JsonObject single)
        {
            var location = ParseLocation(single, workspaceRoot);
            if (location is not null)
            {
                locations.Add(location);
            }
        }

        locations.Sort(CompareLocations);
        return locations;
    }

    public static JsonObject ParseHover(JsonNode? result)
    {
        if (result is not JsonObject hover)
        {
            return new JsonObject
            {
                ["kind"] = "hover",
                ["present"] = false,
                ["range"] = null,
                ["canonical"] = new JsonObject { ["present"] = false, ["range"] = null },
                ["text"] = string.Empty,
            };
        }

        LspRange? range = hover["range"] is null ? null : PathTools.ParseRange(hover["range"]);
        var text = ExtractHoverText(hover["contents"]);
        return new JsonObject
        {
            ["kind"] = "hover",
            ["present"] = true,
            ["range"] = range is null ? null : PathTools.RangeToJson(range),
            ["canonical"] = new JsonObject
            {
                ["present"] = true,
                ["range"] = range is null ? null : PathTools.RangeToJson(range),
            },
            ["text"] = text,
        };
    }

    public static string FormatRange(LspRange range) => string.Create(
        CultureInfo.InvariantCulture,
        $"{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}");

    private static string? ExtractCompletionEditText(JsonObject item, string label)
    {
        if (item["textEdit"] is JsonObject textEdit && textEdit["newText"] is not null)
        {
            return JsonDefaults.GetString(textEdit["newText"]);
        }

        if (item["insertText"] is not null)
        {
            return JsonDefaults.GetString(item["insertText"]);
        }

        if (item["textEditText"] is not null)
        {
            return JsonDefaults.GetString(item["textEditText"]);
        }

        return label;
    }

    private static LspRange? ExtractCompletionRange(JsonObject item)
    {
        if (item["textEdit"] is JsonObject textEdit)
        {
            var rangeNode = textEdit["range"] ?? textEdit["replace"] ?? textEdit["insert"];
            if (rangeNode is not null)
            {
                return PathTools.ParseRange(rangeNode);
            }
        }

        return null;
    }

    private static JsonNode? NormalizeCompletionKind(int? kind)
    {
        if (kind is 5 or 10)
        {
            return JsonValue.Create("member");
        }

        return kind.HasValue ? JsonValue.Create(kind.Value) : null;
    }

    private static string NormalizeParameterLabelText(JsonNode? labelNode, string signatureLabel)
    {
        if (labelNode is JsonValue textValue && textValue.TryGetValue<string>(out var text))
        {
            return NormalizeWhitespace(text);
        }

        if (labelNode is JsonArray offsets && offsets.Count == 2 &&
            JsonDefaults.GetInt(offsets[0]) is { } start &&
            JsonDefaults.GetInt(offsets[1]) is { } end &&
            start >= 0 && end >= start && end <= signatureLabel.Length)
        {
            return NormalizeWhitespace(signatureLabel[start..end]);
        }

        return labelNode is null ? string.Empty : NormalizeWhitespace(JsonDefaults.GetString(labelNode));
    }

    private static string ExtractSignatureName(string label)
    {
        var openParen = label.IndexOf('(', StringComparison.Ordinal);
        return openParen > 0 ? label[..openParen].Trim() : label;
    }

    private static string NormalizeParameterName(string parameterLabel)
    {
        var text = parameterLabel.Trim();
        var end = text.Length;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch is ':' or '?' or '=' || char.IsWhiteSpace(ch))
            {
                end = index;
                break;
            }
        }

        return text[..end];
    }

    private static string NormalizeWhitespace(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private static LocationRecord? ParseLocation(JsonObject location, string workspaceRoot)
    {
        var uriNode = location["uri"] ?? location["targetUri"];
        var rangeNode = location["range"] ?? location["targetSelectionRange"] ?? location["targetRange"];
        if (uriNode is null || rangeNode is null)
        {
            return null;
        }

        var uri = JsonDefaults.GetString(uriNode);
        var range = PathTools.ParseRange(rangeNode);
        return new LocationRecord(
            PathTools.RelativeUri(uri, workspaceRoot),
            range.Start.Line,
            range.Start.Character,
            range.End.Line,
            range.End.Character);
    }

    private static string ExtractHoverText(JsonNode? contentsNode)
    {
        switch (contentsNode)
        {
            case JsonValue value when value.TryGetValue<string>(out var text):
                return text;
            case JsonObject obj when obj["value"] is not null:
                return JsonDefaults.GetString(obj["value"]);
            case JsonArray array:
                return string.Join("\n", array.Select(ExtractHoverText).Where(static text => text.Length > 0));
            default:
                return contentsNode is null ? string.Empty : contentsNode.ToJsonString(CompactOptions);
        }
    }

    private static int CompareDiagnostics(WarmDiagnosticRecord left, WarmDiagnosticRecord right)
    {
        var comparison = string.CompareOrdinal(left.Signature.Path, right.Signature.Path);
        if (comparison != 0) return comparison;
        comparison = left.Signature.StartLine.CompareTo(right.Signature.StartLine);
        if (comparison != 0) return comparison;
        comparison = left.Signature.StartCharacter.CompareTo(right.Signature.StartCharacter);
        if (comparison != 0) return comparison;
        comparison = left.Signature.EndLine.CompareTo(right.Signature.EndLine);
        if (comparison != 0) return comparison;
        comparison = left.Signature.EndCharacter.CompareTo(right.Signature.EndCharacter);
        if (comparison != 0) return comparison;
        comparison = left.Signature.Severity.CompareTo(right.Signature.Severity);
        if (comparison != 0) return comparison;
        return string.CompareOrdinal(left.Signature.Code, right.Signature.Code);
    }

    private static int CompareLocations(LocationRecord left, LocationRecord right)
    {
        var comparison = string.CompareOrdinal(left.Path, right.Path);
        if (comparison != 0) return comparison;
        comparison = left.StartLine.CompareTo(right.StartLine);
        if (comparison != 0) return comparison;
        comparison = left.StartCharacter.CompareTo(right.StartCharacter);
        if (comparison != 0) return comparison;
        comparison = left.EndLine.CompareTo(right.EndLine);
        if (comparison != 0) return comparison;
        return left.EndCharacter.CompareTo(right.EndCharacter);
    }
}
