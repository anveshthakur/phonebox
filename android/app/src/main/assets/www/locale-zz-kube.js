'use strict';
// PhoneBox interface translations for the Kubernetes log widget and Settings › Connections › Kubernetes. See docs/DEVELOPMENT.md for the
// locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.kube.title": "Kubernetes",
      "s.kube.enable": "Read pod logs with kubectl (for the Kubernetes log widget)",
      "s.kube.hint": "Read-only. The agent runs kubectl on this computer with your kubeconfig only while a Kubernetes log widget on an enabled page asks. Enter the contexts and namespaces to allow; the phone can never name others, and the kubeconfig, kubectl path and raw errors stay on this computer.",
      "s.kube.kubectl": "Path to kubectl (empty = from PATH)",
      "s.kube.kubeconfig": "Path to kubeconfig (empty = kubectl's default)",
      "s.kube.contexts": "Allowed contexts (one per line)",
      "s.kube.namespaces": "Allowed namespaces (one per line, empty = all in those contexts)",
      "w.kube.title": "Kubernetes logs",
      "w.kube.pod": "Pod",
      "w.kube.container": "Container",
      "w.kube.loading": "Loading…",
      "w.kube.noPods": "No pods found",
      "w.kube.pickPod": "Choose a pod",
      "w.kube.pickContainer": "Choose a container",
      "w.kube.empty": "No log lines",
      "w.kube.truncated": "Showing the latest lines only",
      "w.kube.err.disabled": "Turn on Kubernetes in Settings",
      "w.kube.err.noKubectl": "kubectl was not found on the computer",
      "w.kube.err.badConfig": "Check the Kubernetes settings",
      "w.kube.err.contextNotAllowed": "This context is not allowed in Settings",
      "w.kube.err.namespaceNotAllowed": "This namespace is not allowed in Settings",
      "w.kube.err.containerRequired": "Choose a container",
      "w.kube.err.notFound": "Pod or container not found",
      "w.kube.err.forbidden": "The cluster refused access",
      "w.kube.err.auth": "Sign in to the cluster on the computer",
      "w.kube.err.network": "Can't reach the cluster",
      "w.kube.err.timeout": "The cluster did not answer in time",
      "w.kube.err.internal": "Could not read the logs"
    }
  }
}));
