import { api, curPage, h, idle, pages, t } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

const ERRORS = ['disabled', 'noKubectl', 'badConfig', 'contextNotAllowed', 'namespaceNotAllowed', 'containerRequired', 'notFound', 'forbidden', 'auth', 'network', 'timeout', 'internal'];
const errText = (kind) => t('w.kube.err.' + (ERRORS.includes(kind) ? kind : 'internal'));

W['kube-logs'] = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const widgetKey = `${page.id}/${w.id}`;
    const fixedContainer = String(o.container || '').trim();
    const intervalMs = Math.min(60, Math.max(2, Number(o.interval) || 3)) * 1000;

    const title = h('div', 'w-title kl-head', String(o.title || '').trim() || t('w.kube.title'));
    const podSel = h('select', 'kl-pick kl-pod');
    podSel.setAttribute('aria-label', t('w.kube.pod'));
    const containerSel = h('select', 'kl-pick kl-container');
    containerSel.setAttribute('aria-label', t('w.kube.container'));
    const controls = h('div', 'kl-controls', podSel, containerSel);
    controls.hidden = true;
    const logs = h('pre', 'kl-logs', t('w.kube.loading'));
    const note = h('div', 'kl-note');
    note.hidden = true;
    const errorView = h('div', 'kl-error');
    errorView.hidden = true;
    box.append(title, controls, logs, errorView, note);

    const option = (value, label, disabled = false) => {
      const el = document.createElement('option');
      el.value = value;
      el.textContent = label;
      if (disabled) el.disabled = true;
      return el;
    };
    const podOptions = (list) => {
      const key = list.map((p) => p.name).join('\n');
      if (podSel.dataset.key === key) return;
      podSel.dataset.key = key;
      podSel.replaceChildren(option('', t('w.kube.pickPod'), true), ...list.map((p) => option(p.name, p.name)));
    };
    const containerOptions = (pod) => {
      const list = pod?.containers || [];
      const key = pod ? `${pod.name}\0${list.map((x) => x.name).join('\n')}` : '';
      if (containerSel.dataset.key === key) return;
      containerSel.dataset.key = key;
      containerSel.replaceChildren(option('', t('w.kube.pickContainer'), true), ...list.map((x) => option(x.name, x.name)));
    };

    let pods = [];
    let podName = '';
    let containerName = '';
    let logsRevision;
    let asked = 0;

    const showMessage = (text, bad, hideControls = false) => {
      if (hideControls) controls.hidden = true;
      errorView.textContent = text;
      errorView.className = 'kl-error' + (bad ? ' bad' : '');
      errorView.hidden = false;
      logs.hidden = true;
      note.textContent = '';
      note.hidden = true;
    };

    const resetLogs = () => {
      logsRevision = undefined;
      errorView.hidden = true;
      logs.hidden = false;
      logs.textContent = t('w.kube.loading');
      logs.scrollTop = 0;
      note.textContent = '';
      note.hidden = true;
    };

    const paintSelectors = (pod, selectedContainer, forceContainer = false) => {
      podOptions(pods);
      const showPod = pods.length > 1;
      const showContainer = !fixedContainer && !!pod && ((pod.containers || []).length > 1 || forceContainer);
      podSel.hidden = !showPod;
      containerSel.hidden = !showContainer;
      controls.hidden = !(showPod || showContainer);
      podSel.value = podName;
      if (showContainer) {
        containerOptions(pod);
        containerSel.value = selectedContainer || '';
      }
    };

    const resolvePod = () => {
      const names = pods.map((p) => p.name);
      if (!podName || !names.includes(podName)) podName = pods.length === 1 ? pods[0].name : '';
      return pods.find((p) => p.name === podName) || null;
    };

    const resolveContainer = (pod) => {
      if (!pod) return '';
      if (fixedContainer) return fixedContainer;
      const names = (pod.containers || []).map((c) => c.name);
      if (containerName && !names.includes(containerName)) containerName = '';
      if (names.length === 1) return names[0];
      return containerName && names.includes(containerName) ? containerName : '';
    };

    const renderLogs = (res) => {
      errorView.hidden = true;
      logs.hidden = false;
      if (res.revision !== logsRevision) {
        const stick = logs.scrollHeight - logs.scrollTop - logs.clientHeight < 24;
        logsRevision = res.revision;
        const lines = Array.isArray(res.lines) ? res.lines : [];
        logs.textContent = lines.length ? lines.join('\n') : t('w.kube.empty');
        if (stick) logs.scrollTop = logs.scrollHeight;
      }
      const truncated = res.truncated === true;
      note.textContent = truncated ? t('w.kube.truncated') : '';
      note.hidden = !truncated;
    };

    const load = async () => {
      const mine = ++asked;
      let r;
      try { r = await api(`/kube/pods?widget=${encodeURIComponent(widgetKey)}`, 'GET', 20000); } catch (_) { r = null; }
      if (mine !== asked) return true;
      if (!r) { showMessage(errText('network'), true, true); return false; }
      if (!r.ok) { showMessage(errText(r.errorKind), true, true); return true; }
      pods = Array.isArray(r.pods) ? r.pods : [];
      const pod = resolvePod();
      if (!pod) {
        paintSelectors(null, '');
        showMessage(pods.length ? t('w.kube.pickPod') : t('w.kube.noPods'), false);
        return true;
      }
      const container = resolveContainer(pod);
      paintSelectors(pod, container);
      if (!container) {
        showMessage(t('w.kube.pickContainer'), false);
        return true;
      }

      const params = new URLSearchParams({ widget: widgetKey, pod: pod.name, container });
      let l;
      try { l = await api(`/kube/logs?${params}`, 'GET', 25000); } catch (_) { l = null; }
      if (mine !== asked) return true;
      if (!l) { showMessage(errText('network'), true); return false; }
      if (!l.ok) {
        const kind = l.errorKind || 'internal';
        if (kind === 'containerRequired' && !fixedContainer) {
          containerName = '';
          logsRevision = undefined;
          paintSelectors(pod, '', true);
          showMessage(t('w.kube.pickContainer'), false);
          return true;
        }
        showMessage(errText(kind), true);
        return true;
      }
      renderLogs(l);
      return true;
    };

    podSel.addEventListener('change', () => {
      podName = podSel.value;
      containerName = '';
      paintSelectors(pods.find((p) => p.name === podName) || null, '');
      resetLogs();
      load();
    });
    containerSel.addEventListener('change', () => {
      containerName = containerSel.value;
      resetLogs();
      load();
    });

    const visible = () => box.isConnected && !idle() && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const tick = every(intervalMs, load);
    return { update: () => { if (visible()) tick(); } };
  },
};
