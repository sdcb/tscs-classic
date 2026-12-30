namespace TypeScriptCS.Session;

/// <summary>
/// A zero-based UTF-16 signature-help request. Trigger metadata is optional so callers can issue
/// manual and retrigger requests through the same snapshot-bound query path.
/// </summary>
public sealed record SignatureHelpRequest(
    string FilePath,
    int Line,
    int Character,
    string? TriggerCharacter = null,
    bool IsRetrigger = false,
    bool RestrictToSyntacticOwners = false);

public sealed record SignatureParameterInformation(
    string Label,
    string? Documentation = null);

public sealed record SignatureInformation(
    string Label,
    string? Documentation,
    IReadOnlyList<SignatureParameterInformation> Parameters,
    int? ActiveParameter = null);

/// <summary>
/// Immutable signature-help facts copied from one snapshot-bound analysis. Active indices are
/// zero-based and use -1 only when the analysis found no active signature or parameter.
/// </summary>
public sealed record SignatureHelpResult(
    IReadOnlyList<SignatureInformation> Signatures,
    int ActiveSignature,
    int ActiveParameter,
    IReadOnlyList<QueryGap> Gaps);
