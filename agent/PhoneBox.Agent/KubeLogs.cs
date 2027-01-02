using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>What went wrong reading a cluster, as a stable kind the phone can map to its own text.</summary>
public static class KubeErrors
{
    public const string Disabled = "disabled";
    public const string NoKubectl = "noKubectl";
    public const string BadConfig = "badConfig";
    public const string ContextNotAllowed = "contextNotAllowed";
    public const string NamespaceNotAllowed = "namespaceNotAllowed";
    public const string ContainerRequired = "containerRequired";
    public const string NotFound = "notFound";
    public const string Forbidden = "forbidden";
    public const string Auth = "auth";
    public const string Network = "network";
    public const string Timeout = "timeout";
    public const string Internal = "internal";
}

public sealed record KubeContainer(string Name, bool Ready, int Restarts);

public sealed record KubePod(string Name, string Phase, IReadOnlyList<KubeContainer> Containers);

/// <summary>Names that reach kubectl arguments: Kubernetes' own DNS label and subdomain shapes.</summary>
internal static partial class KubeNames
{
    internal static bool ValidNamespace(string? s) => s is not null && NamespaceShape().IsMatch(s);

    internal static bool ValidPod(string? s) => s is not null && s.Length <= 253 && PodShape().IsMatch(s);

    internal static bool ValidContainer(string? s) => s is not null && NamespaceShape().IsMatch(s);

    [GeneratedRegex(@"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")]
    private static partial Regex NamespaceShape();

    [GeneratedRegex(@"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*\z")]
    private static partial Regex PodShape();
}

internal static class KubeArgs
{
    internal static ProcessStartInfo Pods(string kubectl, string context, string? ns, string? selector, string? kubeconfig = null)
    {
        RequireKubectl(kubectl);
        RequireContext(context);
        if (ns is not null && !KubeNames.ValidNamespace(ns))
            throw new ArgumentException("Invalid namespace", nameof(ns));

        var info = new ProcessStartInfo { FileName = kubectl, UseShellExecute = false };
        var args = info.ArgumentList;
        AddKubeconfig(args, kubeconfig);
        args.Add("get");
        args.Add("pods");
        args.Add("-o");
        args.Add("json");
        args.Add("--context");
        args.Add(context);
        if (ns is not null)
        {
            args.Add("--namespace");
            args.Add(ns);
        }
        if (!string.IsNullOrEmpty(selector))
        {
            args.Add("--selector");
            args.Add(selector);
        }
        args.Add("--request-timeout=10s");
        return info;
    }

    internal static ProcessStartInfo Logs(string kubectl, string context, string? ns, string pod, string? container, int tail, string? kubeconfig = null)
    {
        RequireKubectl(kubectl);
        RequireContext(context);
        if (!KubeNames.ValidPod(pod)) throw new ArgumentException("Invalid pod name", nameof(pod));
        if (ns is not null && !KubeNames.ValidNamespace(ns))
            throw new ArgumentException("Invalid namespace", nameof(ns));
        if (container is not null && !KubeNames.ValidContainer(container))
            throw new ArgumentException("Invalid container name", nameof(container));
        tail = Math.Clamp(tail, 1, KubeOutput.MaxTailLines);

        var info = new ProcessStartInfo { FileName = kubectl, UseShellExecute = false };
        var args = info.ArgumentList;
        AddKubeconfig(args, kubeconfig);
        args.Add("logs");
        args.Add(pod);
        args.Add("--context");
        args.Add(context);
        if (ns is not null)
        {
            args.Add("--namespace");
            args.Add(ns);
        }
        if (container is not null)
        {
            args.Add("--container");
            args.Add(container);
        }
        args.Add("--tail");
        args.Add(tail.ToString(CultureInfo.InvariantCulture));
        args.Add("--timestamps");
        args.Add("--request-timeout=15s");
        return info;
    }

    private static void AddKubeconfig(Collection<string> args, string? kubeconfig)
    {
        if (string.IsNullOrWhiteSpace(kubeconfig)) return;
        args.Add("--kubeconfig");
        args.Add(kubeconfig.Trim());
    }

    private static void RequireKubectl(string kubectl)
    {
        if (string.IsNullOrWhiteSpace(kubectl)) throw new ArgumentException("Kubectl path is required", nameof(kubectl));
    }

    private static void RequireContext(string context)
    {
        if (string.IsNullOrWhiteSpace(context)) throw new ArgumentException("Context is required", nameof(context));
    }
}

internal static class KubePods
{
    internal static IReadOnlyList<KubePod> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
            throw new JsonException("kubectl output has no items list");

        var pods = new List<KubePod>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new JsonException("pod entry is not an object");

            var name = item.TryGetProperty("metadata", out var metadata) && String(metadata, "name") is { Length: > 0 } podName
                ? podName : null;
            if (name is null) throw new JsonException("pod entry has no name");

            var status = item.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Object ? st : (JsonElement?)null;
            var phase = status is { } s && String(s, "phase") is { Length: > 0 } p ? p : "Unknown";

            var states = new Dictionary<string, (bool Ready, int Restarts)>(StringComparer.Ordinal);
            if (status is { } statusElement
                && statusElement.TryGetProperty("containerStatuses", out var statuses)
                && statuses.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in statuses.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object) continue;
                    if (String(entry, "name") is not { Length: > 0 } containerName) continue;
                    var ready = entry.TryGetProperty("ready", out var readyElement) && readyElement.ValueKind == JsonValueKind.True;
                    var restarts = entry.TryGetProperty("restartCount", out var restartElement)
                        && restartElement.ValueKind == JsonValueKind.Number
                        && restartElement.TryGetInt32(out var count) && count >= 0 ? count : 0;
                    states[containerName] = (ready, restarts);
                }
            }

            var containers = new List<KubeContainer>();
            if (item.TryGetProperty("spec", out var spec)
                && spec.ValueKind == JsonValueKind.Object
                && spec.TryGetProperty("containers", out var specContainers)
                && specContainers.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in specContainers.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object) throw new JsonException("container entry is not an object");
                    if (String(entry, "name") is not { Length: > 0 } containerName)
                        throw new JsonException("container entry has no name");
                    var state = states.TryGetValue(containerName, out var found) ? found : (false, 0);
                    containers.Add(new KubeContainer(containerName, state.Item1, state.Item2));
                }
            }

            pods.Add(new KubePod(name, phase, containers));
        }

        pods.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return pods;
    }

    private static string? String(JsonElement obj, string property) =>
        obj.ValueKind == JsonValueKind.Object
        && obj.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}

internal static class KubeOutput
{
    internal const int MaxTailLines = 500, DefaultTail = 100, MaxOutputBytes = 32 * 1024;

    /// <summary>
    /// The last whole lines kubectl printed, within a line and byte budget. A newest line larger than the byte budget
    /// keeps its trailing UTF-8 text without splitting a character.
    /// </summary>
    internal static (string[] Lines, bool Truncated) Tail(string raw, int maxLines, int maxBytes)
    {
        if (string.IsNullOrEmpty(raw)) return ([], false);

        var split = raw.Split('\n');
        var count = split.Length;
        if (raw[^1] == '\n') count--;
        var truncated = count > maxLines;
        var start = Math.Max(0, count - Math.Max(0, maxLines));
        var lines = new string[count - start];
        for (var i = start; i < count; i++)
        {
            var line = split[i];
            lines[i - start] = line.Length > 0 && line[^1] == '\r' ? line[..^1] : line;
        }

        var totalBytes = 0;
        foreach (var line in lines) totalBytes += Encoding.UTF8.GetByteCount(line);
        if (totalBytes <= maxBytes) return (lines, truncated);

        truncated = true;
        if (maxBytes <= 0) return ([], true);

        var first = lines.Length;
        var bytes = 0;
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var size = Encoding.UTF8.GetByteCount(lines[i]);
            if (bytes + size > maxBytes) break;
            bytes += size;
            first = i;
        }
        if (first < lines.Length) return (lines[first..], true);

        var encoded = Encoding.UTF8.GetBytes(lines[^1]);
        var tail = encoded.AsSpan(Math.Max(0, encoded.Length - maxBytes));
        var skip = 0;
        while (skip < tail.Length && (tail[skip] & 0xC0) == 0x80) skip++;
        return ([Encoding.UTF8.GetString(tail[skip..])], true);
    }
}
