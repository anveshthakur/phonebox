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
      "s.kube.namespaces": "Allowed namespaces (one per line, empty = all in those contexts)"
    }
  }
}));
