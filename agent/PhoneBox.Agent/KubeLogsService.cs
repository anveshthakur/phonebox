using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed class KubeLogsService(ILogger<KubeLogsService> log)
{
    public const string WidgetType = "kube-logs";

    private static readonly TimeSpan PodsTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan LogsTimeout = TimeSpan.FromSeconds(15);

    public sealed record KubePodsAnswer(bool Ok, string? ErrorKind, IReadOnlyList<KubePod> Pods);
    public sealed record KubeLogsAnswer(bool Ok, string? ErrorKind, IReadOnlyList<string> Lines, string? Revision, bool Truncated);

    internal Func<string, string?> FindTool { get; init; } = ToolProcess.Find;
    internal Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ToolProcess.Result>> RunTool { get; init; } =
        (psi, timeout, ct) => ToolProcess.RunAsync(psi, timeout, ct, null);

    internal sealed record KubeScope(string Context, string Namespace, string? Selector, string? Container, int Tail);

    internal static (KubeScope? Scope, string? ErrorKind) ScopeOf(AgentConfig c, WidgetConfig w)
    {
        var k = c.Kubernetes;
        if (!k.Enabled) return (null, KubeErrors.Disabled);
        if (k.Contexts is null || k.Contexts.Count == 0) return (null, KubeErrors.BadConfig);

        var context = (w.Str("context") ?? "").Trim();
        if (context.Length == 0 || context.Length > KubeConfig.MaxName || context.Any(char.IsControl))
            return (null, KubeErrors.BadConfig);
        if (!k.AllowsContext(context)) return (null, KubeErrors.ContextNotAllowed);

        var ns = (w.Str("namespace") ?? "").Trim();
        if (!KubeNames.ValidNamespace(ns)) return (null, KubeErrors.BadConfig);
        if (!k.AllowsNamespace(ns)) return (null, KubeErrors.NamespaceNotAllowed);

        var selectorRaw = (w.Str("selector") ?? "").Trim();
        if (selectorRaw.Length > 1024 || selectorRaw.Any(char.IsControl)) return (null, KubeErrors.BadConfig);
        var selector = selectorRaw.Length == 0 ? null : selectorRaw;

        var containerRaw = (w.Str("container") ?? "").Trim();
        if (containerRaw.Length > 0 && !KubeNames.ValidContainer(containerRaw)) return (null, KubeErrors.BadConfig);
        var container = containerRaw.Length == 0 ? null : containerRaw;

        var tail = Math.Clamp(w.Int("tailLines") ?? KubeOutput.DefaultTail, 1, KubeOutput.MaxTailLines);
        return (new KubeScope(context, ns, selector, container, tail), null);
    }

    public async Task<KubePodsAnswer> Pods(AgentConfig c, WidgetConfig w, CancellationToken ct)
    {
        var (scope, scopeError) = ScopeOf(c, w);
        if (scope is null) return new(false, scopeError, []);

        if (ResolveTool(c) is not { } tool) return new(false, KubeErrors.NoKubectl, []);

        var psi = KubeArgs.Pods(tool, scope.Context, scope.Namespace, scope.Selector, c.Kubernetes.Kubeconfig);
        var (result, failure) = await Execute(psi, PodsTimeout, ct, "pod list");
        if (result is null) return new(false, failure, []);

        try
        {
            return new(true, null, KubePods.Parse(result.Output));
        }
        catch (JsonException)
        {
            log.LogWarning("kubectl pod list returned unreadable JSON");
            return new(false, KubeErrors.Internal, []);
        }
    }

    public async Task<KubeLogsAnswer> Logs(AgentConfig c, WidgetConfig w, string? pod, string? container, CancellationToken ct)
    {
        var (scope, scopeError) = ScopeOf(c, w);
        if (scope is null) return Failed(scopeError);

        var wanted = (pod ?? "").Trim();
        if (!KubeNames.ValidPod(wanted)) return Failed(KubeErrors.NotFound);

        if (ResolveTool(c) is not { } tool) return Failed(KubeErrors.NoKubectl);

        var podsPsi = KubeArgs.Pods(tool, scope.Context, scope.Namespace, scope.Selector, c.Kubernetes.Kubeconfig);
        var (podsResult, podsFailure) = await Execute(podsPsi, PodsTimeout, ct, "pod list");
        if (podsResult is null) return Failed(podsFailure);

        IReadOnlyList<KubePod> pods;
        try
        {
            pods = KubePods.Parse(podsResult.Output);
        }
        catch (JsonException)
        {
            log.LogWarning("kubectl pod list returned unreadable JSON");
            return Failed(KubeErrors.Internal);
        }

        var target = pods.FirstOrDefault(p => string.Equals(p.Name, wanted, StringComparison.Ordinal));
        if (target is null) return Failed(KubeErrors.NotFound);

        string? resolved;
        if (scope.Container is not null)
        {
            if (!target.Containers.Any(x => string.Equals(x.Name, scope.Container, StringComparison.Ordinal)))
                return Failed(KubeErrors.NotFound);
            resolved = scope.Container;
        }
        else
        {
            var requested = (container ?? "").Trim();
            if (requested.Length > 0)
            {
                if (!KubeNames.ValidContainer(requested)
                    || !target.Containers.Any(x => string.Equals(x.Name, requested, StringComparison.Ordinal)))
                    return Failed(KubeErrors.NotFound);
                resolved = requested;
            }
            else if (target.Containers.Count == 1)
            {
                resolved = target.Containers[0].Name;
            }
            else
            {
                return Failed(KubeErrors.ContainerRequired);
            }
        }

        var logsPsi = KubeArgs.Logs(tool, scope.Context, scope.Namespace, target.Name, resolved, scope.Tail, c.Kubernetes.Kubeconfig);
        var (logsResult, logsFailure) = await Execute(logsPsi, LogsTimeout, ct, "logs");
        if (logsResult is null) return Failed(logsFailure);

        var (lines, truncated) = KubeOutput.Tail(logsResult.Output, KubeOutput.MaxTailLines, KubeOutput.MaxOutputBytes);
        return new(true, null, lines, Revision(lines, truncated), truncated);
    }

    private string? ResolveTool(AgentConfig c)
    {
        var configured = c.Kubernetes.Kubectl;
        var tool = string.IsNullOrWhiteSpace(configured) ? "kubectl" : configured.Trim();
        var found = FindTool(tool);
        if (string.IsNullOrWhiteSpace(found)) { log.LogWarning("kubectl not found for {Tool}", tool); return null; }
        return found.Trim();
    }

    private async Task<(ToolProcess.Result? Result, string? Failure)> Execute(ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct, string action)
    {
        try
        {
            var result = await RunTool(psi, timeout, ct);
            if (result.ExitCode == 0) return (result, null);
            var kind = ClassifyFailure(result.Error);
            log.LogWarning("kubectl {Action} failed with exit code {ExitCode}: {Kind}", action, result.ExitCode, kind);
            return (null, kind);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            var kind = ClassifyException(e);
            log.LogWarning("kubectl {Action} failed: {Kind} ({Exception})", action, kind, e.GetType().Name);
            return (null, kind);
        }
    }

    internal static string ClassifyFailure(string? stderr)
    {
        var text = (stderr ?? "").ToLowerInvariant();
        if (text.Length == 0) return KubeErrors.Internal;

        if (text.Contains("context not found", StringComparison.Ordinal)
            || text.Contains("unknown context", StringComparison.Ordinal)
            || text.Contains("no context exists", StringComparison.Ordinal)
            || (text.Contains("context", StringComparison.Ordinal) && text.Contains("does not exist", StringComparison.Ordinal)))
            return KubeErrors.BadConfig;

        if (text.Contains("unauthorized", StringComparison.Ordinal)
            || text.Contains("auth", StringComparison.Ordinal)
            || text.Contains("credentials", StringComparison.Ordinal)
            || text.Contains("invalid bearer token", StringComparison.Ordinal)
            || text.Contains("you must be logged in", StringComparison.Ordinal))
            return KubeErrors.Auth;

        if (text.Contains("forbidden", StringComparison.Ordinal)
            || text.Contains("access denied", StringComparison.Ordinal)
            || text.Contains("cannot list", StringComparison.Ordinal)
            || text.Contains("cannot get", StringComparison.Ordinal))
            return KubeErrors.Forbidden;

        if (text.Contains("notfound", StringComparison.Ordinal)
            || text.Contains("not found", StringComparison.Ordinal)
            || text.Contains("no such pod", StringComparison.Ordinal))
            return KubeErrors.NotFound;

        if (text.Contains("connection refused", StringComparison.Ordinal)
            || text.Contains("no such host", StringComparison.Ordinal)
            || text.Contains("dial tcp", StringComparison.Ordinal)
            || text.Contains("unable to connect", StringComparison.Ordinal)
            || text.Contains("tls handshake", StringComparison.Ordinal)
            || text.Contains("server misbehaving", StringComparison.Ordinal)
            || text.Contains("eof", StringComparison.Ordinal))
            return KubeErrors.Network;

        if (text.Contains("timeout", StringComparison.Ordinal)
            || text.Contains("timed out", StringComparison.Ordinal)
            || text.Contains("deadline exceeded", StringComparison.Ordinal))
            return KubeErrors.Timeout;

        return KubeErrors.Internal;
    }

    internal static string ClassifyException(Exception e) => e switch
    {
        TimeoutException => KubeErrors.Timeout,
        OperationCanceledException => KubeErrors.Timeout,
        IOException or Win32Exception => KubeErrors.NoKubectl,
        _ => KubeErrors.Internal,
    };

    internal static string Revision(IReadOnlyList<string> lines, bool truncated)
    {
        var payload = string.Join('\n', lines) + (truncated ? "\ntruncated" : "\ncomplete");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(digest.AsSpan(0, 8)).ToLowerInvariant();
    }

    private static KubeLogsAnswer Failed(string? kind) => new(false, kind, [], null, false);
}
