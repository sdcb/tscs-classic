namespace TypeScriptCS.IncrementalObserver;

internal sealed class EvidenceLayout
{
    internal EvidenceLayout(string root)
    {
        Root = Path.GetFullPath(root);
        Inputs = Path.Combine(Root, "inputs");
        Baselines = Path.Combine(Root, "baselines");
        Outputs = Path.Combine(Root, "outputs");
    }

    internal string Root { get; }

    internal string Inputs { get; }

    internal string Baselines { get; }

    internal string Outputs { get; }

    internal static EvidenceLayout CreateFresh(string root)
    {
        var layout = new EvidenceLayout(root);
        if (Directory.Exists(layout.Root))
        {
            var hasEntries = Directory.EnumerateFileSystemEntries(layout.Root).Any();
            if (hasEntries)
            {
                throw new InvalidOperationException(
                    $"Evidence directory already contains files and will not be overwritten: {layout.Root}. Choose a fresh --out-root.");
            }
        }

        Directory.CreateDirectory(layout.Inputs);
        Directory.CreateDirectory(layout.Baselines);
        Directory.CreateDirectory(layout.Outputs);
        return layout;
    }

    internal string InputPath(string scenario, params string[] parts) =>
        Path.Combine([Inputs, scenario, .. parts]);

    internal string BaselinePath(string scenario) =>
        Path.Combine(Baselines, scenario, "generations.json");

    internal string WarmOutputPath(string scenario) =>
        Path.Combine(Outputs, scenario, "generations.json");

    internal string DiffPath(string scenario) =>
        Path.Combine(Outputs, scenario, "diff.json");

    internal string ScenarioSummaryPath(string scenario) =>
        Path.Combine(Outputs, scenario, "summary.json");
}
