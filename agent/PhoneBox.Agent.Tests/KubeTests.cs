using System.Text;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class KubeTests
{
    [Fact]
    public void KubernetesIsOffByDefaultAndNormalizesNull()
    {
        var config = new AgentConfig();
        Assert.False(config.Kubernetes.Enabled);
        Assert.False(config.Kubernetes.Configured);
        Assert.Empty(config.Kubernetes.Contexts);
        Assert.Empty(config.Kubernetes.Namespaces);

        var normalized = KubeConfig.Normalized(null);
        Assert.False(normalized.Enabled);
        Assert.NotNull(normalized.Contexts);
        Assert.NotNull(normalized.Namespaces);
        Assert.False(normalized.Configured);
    }

    [Fact]
    public void ContextsAreTrimmedDedupedLimitedAndInvalidEntriesDropped()
    {
        var contexts = new List<string> { " prod ", "prod", "", "  ", "bad\tname", "dev" };
        contexts.AddRange(Enumerable.Range(0, 20).Select(i => $"ctx-{i}"));
        contexts.Add(new string('a', KubeConfig.MaxName + 1));
        var config = KubeConfig.Normalized(new() { Enabled = true, Contexts = contexts });

        Assert.True(config.Configured);
        Assert.Equal(KubeConfig.MaxContexts, config.Contexts.Count);
        Assert.Equal("prod", config.Contexts[0]);
        Assert.Equal("dev", config.Contexts[1]);
        Assert.Equal("ctx-0", config.Contexts[2]);
        Assert.Equal(config.Contexts.Count, config.Contexts.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(config.Contexts, c => c.Contains('\t'));
        Assert.All(config.Contexts, c => Assert.True(c.Length <= KubeConfig.MaxName));
    }

    [Fact]
    public void NamespacesKeepOnlyValidNamesDedupedAndLimited()
    {
        var namespaces = new List<string> { " default ", "default", "Bad", "-bad", "bad-", "--kubeconfig=x", "kube-system", "a.b", "", " " };
        namespaces.AddRange(Enumerable.Range(0, 40).Select(i => $"ns-{i}"));
        var config = KubeConfig.Normalized(new() { Namespaces = namespaces });

        Assert.Equal("default", config.Namespaces[0]);
        Assert.Equal("kube-system", config.Namespaces[1]);
        Assert.Equal(KubeConfig.MaxNamespaces, config.Namespaces.Count);
        Assert.DoesNotContain("Bad", config.Namespaces);
        Assert.DoesNotContain("-bad", config.Namespaces);
        Assert.DoesNotContain("bad-", config.Namespaces);
        Assert.DoesNotContain("--kubeconfig=x", config.Namespaces);
        Assert.DoesNotContain("a.b", config.Namespaces);
    }

    [Fact]
    public void PathsAreTrimmedAndDroppedWhenUnusable()
    {
        var config = KubeConfig.Normalized(new()
        {
            Kubectl = "  /usr/local/bin/kubectl  ",
            Kubeconfig = " /home/me/.kube/config\n",
        });
        Assert.Equal("/usr/local/bin/kubectl", config.Kubectl);
        Assert.Equal("/home/me/.kube/config", config.Kubeconfig);

        Assert.Null(KubeConfig.Normalized(new() { Kubectl = " ", Kubeconfig = "" }).Kubectl);
        Assert.Null(KubeConfig.Normalized(new() { Kubeconfig = "/home/me/.kube/con\nfig" }).Kubeconfig);
        Assert.Null(KubeConfig.Normalized(new() { Kubectl = "/tmp/a\u0001b" }).Kubectl);
        Assert.Null(KubeConfig.Normalized(new() { Kubectl = "/" + new string('a', KubeConfig.MaxPath) }).Kubectl);
        Assert.Equal("/" + new string('a', KubeConfig.MaxPath - 1),
            KubeConfig.Normalized(new() { Kubectl = "/" + new string('a', KubeConfig.MaxPath - 1) }).Kubectl);
    }

    [Fact]
    public void AllowListsMatchExactlyAndEmptyNamespacesAllowAll()
    {
        var config = KubeConfig.Normalized(new()
        {
            Enabled = true,
            Contexts = ["prod", "dev"],
            Namespaces = ["default", "kube-system"],
        });
        Assert.True(config.AllowsContext("prod"));
        Assert.False(config.AllowsContext("Prod"));
        Assert.False(config.AllowsContext("staging"));
        Assert.False(config.AllowsContext(null));
        Assert.False(config.AllowsContext(""));

        Assert.True(config.AllowsNamespace("default"));
        Assert.True(config.AllowsNamespace("kube-system"));
        Assert.False(config.AllowsNamespace("kube-system "));
        Assert.False(config.AllowsNamespace("other"));
        Assert.False(config.AllowsNamespace(null));
        Assert.False(config.AllowsNamespace(""));

        var open = KubeConfig.Normalized(new() { Enabled = true, Contexts = ["prod"] });
        Assert.True(open.AllowsNamespace("anything"));
        Assert.True(open.AllowsNamespace("default"));
        Assert.False(open.AllowsNamespace(null));
        Assert.False(open.AllowsNamespace(""));
    }

    [Fact]
    public void NamesValidateKubernetesShapesAndRejectArgumentInjection()
    {
        foreach (var valid in new[] { "default", "kube-system", "a", "a1", new string('a', 63) })
        {
            Assert.True(KubeNames.ValidNamespace(valid), valid);
            Assert.True(KubeNames.ValidContainer(valid), valid);
        }
        foreach (var invalid in new[] { "", "Bad", "-bad", "bad-", "a_b", "a.b", "--kubeconfig=x", "a b", "a\n", "a\nb", new string('a', 64), null })
        {
            Assert.False(KubeNames.ValidNamespace(invalid), invalid ?? "<null>");
            Assert.False(KubeNames.ValidContainer(invalid), invalid ?? "<null>");
        }

        var longestPod = string.Join('.', new string('a', 63), new string('b', 63), new string('c', 63), new string('d', 61));
        Assert.Equal(253, longestPod.Length);
        foreach (var valid in new[] { "web-0", "web.example", "a", longestPod })
            Assert.True(KubeNames.ValidPod(valid), valid);
        foreach (var invalid in new[] { "", "Web-0", "-web", "web-", "web_0", "a..b", "a.-b", "a.b-", "--kubeconfig=x", "a b", "a\n", new string('a', 254), null })
            Assert.False(KubeNames.ValidPod(invalid), invalid ?? "<null>");
    }

    [Fact]
    public void PodsArgumentsIncludeOptionalFlagsOnlyWhenGiven()
    {
        var full = KubeArgs.Pods("/usr/bin/kubectl", "prod", "default", "app=web");
        Assert.Equal("/usr/bin/kubectl", full.FileName);
        Assert.False(full.UseShellExecute);
        Assert.Equal(["get", "pods", "-o", "json", "--context", "prod", "--namespace", "default", "--selector", "app=web", "--request-timeout=10s"], full.ArgumentList);

        var bare = KubeArgs.Pods("kubectl", "prod", null, null);
        Assert.Equal(["get", "pods", "-o", "json", "--context", "prod", "--request-timeout=10s"], bare.ArgumentList);

        Assert.Throws<ArgumentException>(() => KubeArgs.Pods("", "prod", null, null));
        Assert.Throws<ArgumentException>(() => KubeArgs.Pods("kubectl", " ", null, null));
        Assert.Throws<ArgumentException>(() => KubeArgs.Pods("kubectl", "prod", "Bad", null));
        Assert.Throws<ArgumentException>(() => KubeArgs.Pods("kubectl", "prod", "-bad", null));
    }

    [Fact]
    public void KubeconfigArgumentsAreTrimmedAndAddedBeforeSubcommand()
    {
        var pods = KubeArgs.Pods("kubectl", "prod", "default", "app=web", "  /home/me/.kube/config  ");
        Assert.Equal(["--kubeconfig", "/home/me/.kube/config", "get", "pods", "-o", "json", "--context", "prod", "--namespace", "default", "--selector", "app=web", "--request-timeout=10s"], pods.ArgumentList);

        var logs = KubeArgs.Logs("kubectl", "prod", null, "web-0", "app", 50, "/tmp/kube/config");
        Assert.Equal(["--kubeconfig", "/tmp/kube/config", "logs", "web-0", "--context", "prod", "--container", "app", "--tail", "50", "--timestamps", "--request-timeout=15s"], logs.ArgumentList);

        foreach (var blank in new string?[] { null, "", "   ", "\t" })
        {
            Assert.Equal(["get", "pods", "-o", "json", "--context", "prod", "--request-timeout=10s"], KubeArgs.Pods("kubectl", "prod", null, null, blank).ArgumentList);
            Assert.Equal(["logs", "web-0", "--context", "prod", "--tail", "10", "--timestamps", "--request-timeout=15s"], KubeArgs.Logs("kubectl", "prod", null, "web-0", null, 10, blank).ArgumentList);
        }
    }

    [Fact]
    public void LogsArgumentsClampTailAndRejectInvalidNames()
    {
        var full = KubeArgs.Logs("/usr/bin/kubectl", "prod", "default", "web-0", "app", 100);
        Assert.False(full.UseShellExecute);
        Assert.Equal(["logs", "web-0", "--context", "prod", "--namespace", "default", "--container", "app", "--tail", "100", "--timestamps", "--request-timeout=15s"], full.ArgumentList);

        var bare = KubeArgs.Logs("kubectl", "prod", null, "web-0", null, 0);
        Assert.Equal(["logs", "web-0", "--context", "prod", "--tail", "1", "--timestamps", "--request-timeout=15s"], bare.ArgumentList);

        var clamped = KubeArgs.Logs("kubectl", "prod", null, "web-0", null, 9999);
        Assert.Equal("500", clamped.ArgumentList[clamped.ArgumentList.IndexOf("--tail") + 1]);

        Assert.Throws<ArgumentException>(() => KubeArgs.Logs("", "prod", null, "web-0", null, 10));
        Assert.Throws<ArgumentException>(() => KubeArgs.Logs("kubectl", "", null, "web-0", null, 10));
        Assert.Throws<ArgumentException>(() => KubeArgs.Logs("kubectl", "prod", null, "Bad_Pod", null, 10));
        Assert.Throws<ArgumentException>(() => KubeArgs.Logs("kubectl", "prod", null, "web-0", "--kubeconfig=x", 10));
        Assert.Throws<ArgumentException>(() => KubeArgs.Logs("kubectl", "prod", "Bad", "web-0", null, 10));
    }

    [Fact]
    public void PodsJsonIsParsedInSpecOrderAndSortedByName()
    {
        const string json = """
        {
          "kind": "List",
          "items": [
            {
              "metadata": { "name": "web-2" },
              "spec": { "containers": [ { "name": "sidecar" }, { "name": "app" } ] },
              "status": {
                "phase": "Running",
                "containerStatuses": [
                  { "name": "app", "ready": true, "restartCount": 3 },
                  { "name": "sidecar", "ready": false, "restartCount": 1 }
                ]
              }
            },
            {
              "metadata": { "name": "api" },
              "spec": { "containers": [ { "name": "api" } ] },
              "status": {
                "phase": "Pending",
                "containerStatuses": [ { "name": "api", "ready": true, "restartCount": 2 } ]
              }
            },
            {
              "metadata": { "name": "db-0" },
              "spec": { "containers": [ { "name": "db" }, { "name": "metrics" } ] },
              "status": {}
            }
          ]
        }
        """;

        var pods = KubePods.Parse(json);
        Assert.Equal(["api", "db-0", "web-2"], pods.Select(p => p.Name));
        Assert.Equal("Pending", pods[0].Phase);
        Assert.Equal([new KubeContainer("api", true, 2)], pods[0].Containers);

        Assert.Equal("Unknown", pods[1].Phase);
        Assert.Equal([new KubeContainer("db", false, 0), new KubeContainer("metrics", false, 0)], pods[1].Containers);

        Assert.Equal("Running", pods[2].Phase);
        Assert.Equal([new KubeContainer("sidecar", false, 1), new KubeContainer("app", true, 3)], pods[2].Containers);
    }

    [Fact]
    public void MalformedPodsJsonThrows()
    {
        foreach (var json in new[]
        {
            "not json",
            "{}",
            """{"items": {}}""",
            """{"items": [ "x" ]}""",
            """{"items": [ { "spec": {} } ]}""",
            """{"items": [ { "metadata": { "name": "web" }, "spec": { "containers": [ {} ] } } ]}""",
        })
            Assert.ThrowsAny<JsonException>(() => KubePods.Parse(json));
    }

    private static void AssertTail(string raw, int maxLines, int maxBytes, string[] expected, bool truncated)
    {
        var result = KubeOutput.Tail(raw, maxLines, maxBytes);
        Assert.Equal(expected, result.Lines);
        Assert.Equal(truncated, result.Truncated);
    }

    [Fact]
    public void TailHandlesEmptyTrailingAndInteriorNewlines()
    {
        AssertTail("", 100, 1024, [], false);
        AssertTail(null!, 100, 1024, [], false);
        AssertTail("a\nb\n", 100, 1024, ["a", "b"], false);
        AssertTail("a\r\nb\r\n", 100, 1024, ["a", "b"], false);
        AssertTail("a\n\nb", 100, 1024, ["a", "", "b"], false);
        AssertTail("\n", 100, 1024, [""], false);
    }

    [Fact]
    public void TailKeepsOnlyNewestLines()
    {
        AssertTail("1\n2\n3\n4\n", 2, 1024, ["3", "4"], true);
        AssertTail("1\n2", 5, 1024, ["1", "2"], false);
    }

    [Fact]
    public void TailDropsOldWholeLinesToFitBytes()
    {
        AssertTail("aaaa\nbbbb\ncc", 10, 7, ["bbbb", "cc"], true);
    }

    [Fact]
    public void TailKeepsValidUtf8WhenNewestLineIsTooLarge()
    {
        AssertTail("é✓é", 10, 5, ["✓é"], true);
        AssertTail("é✓é", 10, 4, ["é"], true);
        AssertTail("é✓é", 10, 3, ["é"], true);
        AssertTail("é✓é", 10, 2, ["é"], true);
        AssertTail("é✓é", 10, 1, [""], true);
        AssertTail("0123456789", 10, 4, ["6789"], true);
        AssertTail("old\n" + "é✓" + new string('x', 20), 1, 10, ["xxxxxxxxxx"], true);

        var result = KubeOutput.Tail("é✓é", 10, 4);
        Assert.True(result.Truncated);
        Assert.Equal("é", result.Lines[0]);
        Assert.True(Encoding.UTF8.GetByteCount(result.Lines[0]) <= 4);
        Assert.DoesNotContain('\uFFFD', result.Lines[0]);
    }
}
