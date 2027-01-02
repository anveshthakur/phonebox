using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class KubeServiceTests
{
    private const string PodsJson = """
    {
      "items": [
        {
          "metadata": { "name": "api-0" },
          "spec": { "containers": [ { "name": "api" } ] },
          "status": { "phase": "Running", "containerStatuses": [ { "name": "api", "ready": true, "restartCount": 1 } ] }
        },
        {
          "metadata": { "name": "web-0" },
          "spec": { "containers": [ { "name": "app" }, { "name": "sidecar" } ] },
          "status": { "phase": "Running", "containerStatuses": [ { "name": "app", "ready": true, "restartCount": 0 }, { "name": "sidecar", "ready": true, "restartCount": 0 } ] }
        }
      ]
    }
    """;

    private static AgentConfig Config(bool enabled = true, string? kubectl = "/fake/kubectl", string? kubeconfig = null, string[]? contexts = null)
    {
        return new AgentConfig
        {
            Kubernetes = new KubeConfig
            {
                Enabled = enabled,
                Kubectl = kubectl,
                Kubeconfig = kubeconfig,
                Contexts = [.. contexts ?? ["prod"]],
                Namespaces = ["default", "kube-system"],
            },
        };
    }

    private static WidgetConfig Widget(string? context = "prod", string? ns = "default", string? selector = null, string? container = null, int? tailLines = null)
    {
        var w = new WidgetConfig { Type = KubeLogsService.WidgetType };
        if (context is not null) w.Set("context", context);
        if (ns is not null) w.Set("namespace", ns);
        if (selector is not null) w.Set("selector", selector);
        if (container is not null) w.Set("container", container);
        if (tailLines is not null) w.Set("tailLines", tailLines.Value);
        return w;
    }

    private static KubeLogsService Service(
        Func<ProcessStartInfo, TimeSpan, Task<ToolProcess.Result>> run,
        List<(ProcessStartInfo Psi, TimeSpan Timeout)>? calls = null,
        string? tool = "/usr/bin/kubectl")
    {
        return new KubeLogsService(NullLogger<KubeLogsService>.Instance)
        {
            FindTool = _ => tool,
            RunTool = (psi, timeout, ct) =>
            {
                calls?.Add((psi, timeout));
                return run(psi, timeout);
            },
        };
    }

    private static async Task<(KubeLogsService.KubeLogsAnswer Answer, List<(ProcessStartInfo Psi, TimeSpan Timeout)> Calls)> RunLogs(
        WidgetConfig widget, string? pod, string? container, string podsJson = PodsJson, string logsText = "", string? kubeconfig = null)
    {
        var calls = new List<(ProcessStartInfo Psi, TimeSpan Timeout)>();
        var service = Service((psi, _) => Task.FromResult(psi.ArgumentList.Contains("logs")
            ? new ToolProcess.Result(0, logsText, "")
            : new ToolProcess.Result(0, podsJson, "")), calls);
        var answer = await service.Logs(Config(kubeconfig: kubeconfig), widget, pod, container, CancellationToken.None);
        return (answer, calls);
    }

    [Fact]
    public void ScopeChecksEnablementAllowListsAndOptions()
    {
        var enabled = Config();
        var ok = Widget();

        var (scope, error) = KubeLogsService.ScopeOf(enabled, ok);
        Assert.Null(error);
        Assert.Equal(new KubeLogsService.KubeScope("prod", "default", null, null, KubeOutput.DefaultTail), scope);

        Assert.Equal(KubeErrors.Disabled, KubeLogsService.ScopeOf(Config(enabled: false), ok).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(Config(contexts: []), ok).ErrorKind);

        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(context: null)).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(context: "bad\nctx")).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(context: new string('a', 254))).ErrorKind);
        Assert.Equal(KubeErrors.ContextNotAllowed, KubeLogsService.ScopeOf(enabled, Widget(context: "staging")).ErrorKind);

        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(ns: null)).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(ns: "Bad")).ErrorKind);
        Assert.Equal(KubeErrors.NamespaceNotAllowed, KubeLogsService.ScopeOf(enabled, Widget(ns: "other")).ErrorKind);

        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(container: "Bad_Container")).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(selector: "a\nb")).ErrorKind);
        Assert.Equal(KubeErrors.BadConfig, KubeLogsService.ScopeOf(enabled, Widget(selector: new string('a', 1025))).ErrorKind);

        var full = KubeLogsService.ScopeOf(enabled, Widget(selector: "  app=web  ", container: "  app  ", tailLines: 9999));
        Assert.Null(full.ErrorKind);
        Assert.Equal("app=web", full.Scope!.Selector);
        Assert.Equal("app", full.Scope.Container);
        Assert.Equal(KubeOutput.MaxTailLines, full.Scope.Tail);

        var blank = KubeLogsService.ScopeOf(enabled, Widget(selector: "   ", container: "  ", tailLines: 0));
        Assert.Null(blank.Scope!.Selector);
        Assert.Null(blank.Scope.Container);
        Assert.Equal(1, blank.Scope.Tail);

        Assert.Equal(42, KubeLogsService.ScopeOf(enabled, Widget(tailLines: 42)).Scope!.Tail);
    }

    [Fact]
    public async Task PodsRunsKubectlWithScopeAndKubeconfig()
    {
        var calls = new List<(ProcessStartInfo Psi, TimeSpan Timeout)>();
        var service = Service((_, _) => Task.FromResult(new ToolProcess.Result(0, PodsJson, "")), calls);
        var answer = await service.Pods(Config(kubeconfig: "  /home/me/.kube/config "), Widget(selector: "app=web"), default);

        Assert.True(answer.Ok);
        Assert.Null(answer.ErrorKind);
        Assert.Equal(["api-0", "web-0"], answer.Pods.Select(p => p.Name));
        var call = Assert.Single(calls);
        Assert.Equal(TimeSpan.FromSeconds(12), call.Timeout);
        Assert.Equal("/usr/bin/kubectl", call.Psi.FileName);
        Assert.Equal(["--kubeconfig", "/home/me/.kube/config", "get", "pods", "-o", "json", "--context", "prod", "--namespace", "default", "--selector", "app=web", "--request-timeout=10s"], call.Psi.ArgumentList);
    }

    [Fact]
    public async Task PodsAndLogsReportMissingKubectl()
    {
        foreach (var tool in new[] { null, "", "   " })
        {
            var service = Service((_, _) => throw new InvalidOperationException("must not run"), tool: tool);
            var pods = await service.Pods(Config(), Widget(), default);
            Assert.False(pods.Ok);
            Assert.Equal(KubeErrors.NoKubectl, pods.ErrorKind);
            Assert.Empty(pods.Pods);

            var logs = await service.Logs(Config(), Widget(), "api-0", null, default);
            Assert.False(logs.Ok);
            Assert.Equal(KubeErrors.NoKubectl, logs.ErrorKind);
            Assert.Empty(logs.Lines);
        }
    }

    [Fact]
    public async Task FailuresExposeOnlyTheClassifiedKind()
    {
        const string secret = "error: You must be logged in to the server (Unauthorized): secret-token";
        var service = Service((_, _) => Task.FromResult(new ToolProcess.Result(1, "", secret)));
        var pods = await service.Pods(Config(), Widget(), default);

        Assert.False(pods.Ok);
        Assert.Equal(KubeErrors.Auth, pods.ErrorKind);
        Assert.Empty(pods.Pods);
        var json = JsonSerializer.Serialize(pods);
        Assert.DoesNotContain("secret-token", json);
        Assert.DoesNotContain("logged in", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MalformedPodsJsonIsInternal()
    {
        var service = Service((_, _) => Task.FromResult(new ToolProcess.Result(0, "not json", "")));
        var pods = await service.Pods(Config(), Widget(), default);
        Assert.False(pods.Ok);
        Assert.Equal(KubeErrors.Internal, pods.ErrorKind);
        Assert.Empty(pods.Pods);

        var (logs, _) = await RunLogs(Widget(), "api-0", null, podsJson: "not json");
        Assert.Equal(KubeErrors.Internal, logs.ErrorKind);
    }

    [Fact]
    public async Task TimeoutsAndToolExceptionsMapToKinds()
    {
        var timeout = Service((_, _) => Task.FromException<ToolProcess.Result>(new TimeoutException("slow")));
        Assert.Equal(KubeErrors.Timeout, (await timeout.Pods(Config(), Widget(), default)).ErrorKind);

        var canceled = Service((_, _) => Task.FromException<ToolProcess.Result>(new OperationCanceledException()));
        Assert.Equal(KubeErrors.Timeout, (await canceled.Pods(Config(), Widget(), default)).ErrorKind);

        var startFail = Service((_, _) => Task.FromException<ToolProcess.Result>(new IOException("missing")));
        Assert.Equal(KubeErrors.NoKubectl, (await startFail.Pods(Config(), Widget(), default)).ErrorKind);

        var other = Service((_, _) => Task.FromException<ToolProcess.Result>(new InvalidOperationException("boom")));
        Assert.Equal(KubeErrors.Internal, (await other.Pods(Config(), Widget(), default)).ErrorKind);
    }

    [Fact]
    public async Task CallerCancellationRethrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var service = Service((_, _) => Task.FromException<ToolProcess.Result>(new OperationCanceledException(cts.Token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.Pods(Config(), Widget(), cts.Token));
    }

    [Theory]
    [InlineData("error: context not found", KubeErrors.BadConfig)]
    [InlineData("error: unknown context \"x\"", KubeErrors.BadConfig)]
    [InlineData("error: You must be logged in to the server (Unauthorized)", KubeErrors.Auth)]
    [InlineData("error: invalid bearer token", KubeErrors.Auth)]
    [InlineData("error: pods is forbidden: User cannot list resource", KubeErrors.Forbidden)]
    [InlineData("error: access denied", KubeErrors.Forbidden)]
    [InlineData("Error from server (NotFound): pods \"x\" not found", KubeErrors.NotFound)]
    [InlineData("error: no such pod", KubeErrors.NotFound)]
    [InlineData("Unable to connect to the server: dial tcp 10.0.0.1:6443: connect: connection refused", KubeErrors.Network)]
    [InlineData("dial tcp: lookup k8s: no such host", KubeErrors.Network)]
    [InlineData("error: context deadline exceeded", KubeErrors.Timeout)]
    [InlineData("i/o timeout", KubeErrors.Timeout)]
    [InlineData("something odd happened", KubeErrors.Internal)]
    [InlineData("", KubeErrors.Internal)]
    public void FailureClassification(string stderr, string expected) =>
        Assert.Equal(expected, KubeLogsService.ClassifyFailure(stderr));

    [Fact]
    public async Task LogsRequiresValidKnownPod()
    {
        var calls = new List<(ProcessStartInfo Psi, TimeSpan Timeout)>();
        var service = Service((_, _) => Task.FromResult(new ToolProcess.Result(0, PodsJson, "")), calls);

        var invalid = await service.Logs(Config(), Widget(), "Bad_Pod", null, default);
        Assert.Equal(KubeErrors.NotFound, invalid.ErrorKind);
        Assert.Empty(calls);

        var missing = await service.Logs(Config(), Widget(), "gone-0", null, default);
        Assert.Equal(KubeErrors.NotFound, missing.ErrorKind);
        Assert.Single(calls);

        var noPod = await service.Logs(Config(), Widget(), null, null, default);
        Assert.Equal(KubeErrors.NotFound, noPod.ErrorKind);
    }

    [Fact]
    public async Task LogsSelectsSoleContainerAndPassesScope()
    {
        var (answer, calls) = await RunLogs(Widget(selector: "app=web", tailLines: 25), "api-0", null, logsText: "a\nb\n", kubeconfig: "/tmp/kube");

        Assert.True(answer.Ok);
        Assert.Null(answer.ErrorKind);
        Assert.Equal(["a", "b"], answer.Lines);
        Assert.False(answer.Truncated);
        Assert.Equal(2, calls.Count);
        Assert.Equal(TimeSpan.FromSeconds(12), calls[0].Timeout);
        Assert.Equal(TimeSpan.FromSeconds(15), calls[1].Timeout);
        Assert.Equal(["--kubeconfig", "/tmp/kube", "get", "pods", "-o", "json", "--context", "prod", "--namespace", "default", "--selector", "app=web", "--request-timeout=10s"], calls[0].Psi.ArgumentList);
        Assert.Equal(["--kubeconfig", "/tmp/kube", "logs", "api-0", "--context", "prod", "--namespace", "default", "--container", "api", "--tail", "25", "--timestamps", "--request-timeout=15s"], calls[1].Psi.ArgumentList);
    }

    [Fact]
    public async Task LogsRejectsUnknownOrInvalidRequestedContainer()
    {
        var (wrong, calls) = await RunLogs(Widget(), "web-0", "missing");
        Assert.Equal(KubeErrors.NotFound, wrong.ErrorKind);
        Assert.Single(calls);

        var (invalid, _) = await RunLogs(Widget(), "web-0", "Bad_Container");
        Assert.Equal(KubeErrors.NotFound, invalid.ErrorKind);
    }

    [Fact]
    public async Task MultiContainerPodWithoutChoiceNeedsContainer()
    {
        var (answer, calls) = await RunLogs(Widget(), "web-0", null);
        Assert.False(answer.Ok);
        Assert.Equal(KubeErrors.ContainerRequired, answer.ErrorKind);
        Assert.Single(calls);
    }

    [Fact]
    public async Task MultiContainerPodUsesRequestedContainer()
    {
        var (answer, calls) = await RunLogs(Widget(), "web-0", "sidecar", logsText: "line\n");
        Assert.True(answer.Ok);
        Assert.Equal(["line"], answer.Lines);
        var args = calls[1].Psi.ArgumentList;
        Assert.Equal("sidecar", args[args.IndexOf("--container") + 1]);
    }

    [Fact]
    public async Task WidgetContainerOptionWinsOverRequest()
    {
        var (answer, calls) = await RunLogs(Widget(container: "app"), "web-0", "sidecar");
        Assert.True(answer.Ok);
        var args = calls[1].Psi.ArgumentList;
        Assert.Equal("app", args[args.IndexOf("--container") + 1]);

        var (missing, calls2) = await RunLogs(Widget(container: "gone"), "web-0", null);
        Assert.False(missing.Ok);
        Assert.Equal(KubeErrors.NotFound, missing.ErrorKind);
        Assert.Single(calls2);
    }

    [Fact]
    public async Task RevisionTracksKeptLinesAndTruncation()
    {
        var (first, _) = await RunLogs(Widget(), "api-0", null, logsText: "one\ntwo\n");
        var (same, _) = await RunLogs(Widget(), "api-0", null, logsText: "one\ntwo\n");
        var (changed, _) = await RunLogs(Widget(), "api-0", null, logsText: "one\nthree\n");

        Assert.NotNull(first.Revision);
        Assert.Equal(16, first.Revision!.Length);
        Assert.Matches("^[0-9a-f]{16}$", first.Revision);
        Assert.Equal(first.Revision, same.Revision);
        Assert.NotEqual(first.Revision, changed.Revision);

        var output = string.Join('\n', Enumerable.Range(0, 600).Select(i => $"line-{i}")) + "\n";
        var (truncated, _) = await RunLogs(Widget(), "api-0", null, logsText: output);
        Assert.True(truncated.Truncated);
        Assert.Equal(KubeOutput.MaxTailLines, truncated.Lines.Count);
        Assert.Equal("line-100", truncated.Lines[0]);
        Assert.Equal("line-599", truncated.Lines[^1]);
        Assert.NotEqual(first.Revision, truncated.Revision);
    }

    [Fact]
    public async Task LogsFailureClassifiesFromStderr()
    {
        var calls = new List<(ProcessStartInfo Psi, TimeSpan Timeout)>();
        var service = Service((psi, _) => Task.FromResult(psi.ArgumentList.Contains("logs")
            ? new ToolProcess.Result(1, "", "Unable to connect to the server: dial tcp 10.0.0.1:6443: connect: connection refused")
            : new ToolProcess.Result(0, PodsJson, "")), calls);
        var answer = await service.Logs(Config(), Widget(), "api-0", null, default);

        Assert.False(answer.Ok);
        Assert.Equal(KubeErrors.Network, answer.ErrorKind);
        Assert.Empty(answer.Lines);
        Assert.Null(answer.Revision);
        Assert.False(answer.Truncated);
        var json = JsonSerializer.Serialize(answer);
        Assert.DoesNotContain("dial tcp", json);
    }
}
