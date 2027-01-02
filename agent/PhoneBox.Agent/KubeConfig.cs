using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// Kubernetes clusters for the kubectl log widget (Settings › Connections › Kubernetes). Off by default. The kubectl
/// path, kubeconfig path and the allowed contexts and namespaces stay on this computer.
/// </summary>
public sealed class KubeConfig
{
    internal const int MaxContexts = 16, MaxNamespaces = 32, MaxName = 253, MaxPath = 1024;

    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
    /// <summary>Path to kubectl; null uses kubectl from PATH.</summary>
    public string? Kubectl { get; set; }
    /// <summary>Path to the kubeconfig file; null uses kubectl's own default.</summary>
    public string? Kubeconfig { get; set; }
    /// <summary>Contexts the widget may use. Empty means no cluster is allowed, so the widget stays off.</summary>
    public List<string> Contexts { get; set; } = [];
    /// <summary>Namespaces the widget may use. Empty means every namespace in the allowed contexts.</summary>
    public List<string> Namespaces { get; set; } = [];

    [JsonIgnore]
    public bool Configured => Enabled && Contexts.Count > 0;

    internal static KubeConfig Normalized(KubeConfig? c)
    {
        c ??= new();
        c.Kubectl = CleanPath(c.Kubectl);
        c.Kubeconfig = CleanPath(c.Kubeconfig);
        c.Contexts = CleanContexts(c.Contexts);
        c.Namespaces = CleanNamespaces(c.Namespaces);
        return c;
    }

    internal bool AllowsContext(string? context) =>
        !string.IsNullOrEmpty(context) && Contexts.Contains(context, StringComparer.Ordinal);

    /// <summary>
    /// Whether a namespace is allowed in the allowed contexts. An empty list allows every namespace; the endpoint still
    /// checks the context against <see cref="AllowsContext"/>.
    /// </summary>
    internal bool AllowsNamespace(string? ns) =>
        !string.IsNullOrEmpty(ns) && (Namespaces.Count == 0 || Namespaces.Contains(ns, StringComparer.Ordinal));

    private static string? CleanPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var trimmed = path.Trim();
        return trimmed.Length is > 0 and <= MaxPath && !trimmed.Any(char.IsControl) ? trimmed : null;
    }

    private static List<string> CleanContexts(List<string>? contexts)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var context in contexts ?? [])
        {
            if (context is null) continue;
            var trimmed = context.Trim();
            if (trimmed.Length is 0 or > MaxName || trimmed.Any(char.IsControl)) continue;
            if (seen.Add(trimmed)) result.Add(trimmed);
            if (result.Count == MaxContexts) break;
        }
        return result;
    }

    private static List<string> CleanNamespaces(List<string>? namespaces)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ns in namespaces ?? [])
        {
            if (ns is null) continue;
            var trimmed = ns.Trim();
            if (!KubeNames.ValidNamespace(trimmed)) continue;
            if (seen.Add(trimmed)) result.Add(trimmed);
            if (result.Count == MaxNamespaces) break;
        }
        return result;
    }
}
