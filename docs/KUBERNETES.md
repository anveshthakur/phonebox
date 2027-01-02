# Kubernetes logs widget

Read-only pod logs from a Kubernetes cluster on the PhoneBox panel. The computer runs `kubectl` with your kubeconfig; the phone never receives the kubeconfig, the kubectl path, the allowlists or raw kubectl errors.

## Setup

1. Install `kubectl` on the computer and make sure the contexts you want are reachable from your kubeconfig.
2. Open **Settings › Connections › Kubernetes**.
3. Turn on **Read pod logs with kubectl**.
4. Leave the kubectl and kubeconfig paths empty to use `kubectl` from `PATH` and kubectl's default kubeconfig, or enter their paths.
5. Add the CLI contexts you allow, one per line. Add namespaces too if you want to limit which ones the phone may read; an empty namespace list allows every namespace in those contexts.
6. Add a **Kubernetes logs** widget to a page and set its options.

## Widget options

| Option | Meaning |
| --- | --- |
| Title | The heading shown on the card |
| Context | Must match one of the allowed contexts in Settings |
| Namespace | A namespace allowed for that context |
| Pod label selector | Optional; empty lists every pod in the namespace |
| Container | Optional; empty shows the sole container or lets you pick when a pod has several |
| Lines to show | How many trailing lines kubectl returns, 10 to 500 |
| Every (seconds) | Refresh interval, 2 to 60 seconds |

The widget lists pods matching its own options. Tap the pod selector to choose another pod, and the container selector when the pod has more than one container. A single matching pod loads automatically. Polling and kubectl runs continue only while the card is visible on the current page.

## Safety and limits

The agent resolves the widget from the page and widget id on each request, reads the context, namespace and selector from that saved widget, and checks them against the Settings allowlists. The pod and container requested by the phone must exist in the live pod list for that scope. Arguments are passed to `kubectl` without a shell, and names are validated before they reach it.

The widget is read-only. It does not delete, restart, exec or scale anything. Log output is capped to the widget's line count and 32 KB and sent with a revision hash so the panel redraws only when the text changes. The agent does not persist pod lists or log lines.

The widget is a snapshot poller in this version, not a streaming `kubectl logs -f` session. Each refresh runs a live pod list check and then `kubectl logs` for the chosen pod and container.

## Development

The agent service lives in `agent/PhoneBox.Agent/KubeLogsService.cs` with pure helpers in `KubeLogs.cs` and `KubeConfig.cs`. Phone routes are `GET /api/kube/pods` and `GET /api/kube/logs`, both marked with `.ForPhone` and listed in `Lan.AllowedOverLan`.

Run the focused tests:

```sh
dotnet test agent/PhoneBox.Agent.Tests --filter Kube
cd tools/ui-tests && npx playwright test kube-logs-widget.spec.js
```

The web demo mocks both endpoints in `tools/pages/demo.js`. Its selector match is approximate: a selector containing `api` returns `api-0`, one containing `web` returns `web-0`, and other non-empty selectors return no pods.
