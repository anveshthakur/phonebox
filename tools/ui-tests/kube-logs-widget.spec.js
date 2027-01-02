// The Kubernetes logs widget: pod and container pickers, the demo's made-up pods and its error mapping.
const { test, expect } = require('@playwright/test');

const KUBERNETES = { enabled: true, contexts: ['demo'], namespaces: ['default'] };
const config = (options = {}, { kubernetes = KUBERNETES, language = 'en', size = { w: 6, h: 5 } } = {}) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display: { language }, kubernetes,
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'k', type: 'kube-logs', x: 0, y: 0, ...size, options: { context: 'demo', namespace: 'default', ...options } }] }],
});
async function open(page, cfg) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  await page.goto('/panel/');
  await page.reload();
}

test('the pod and container pickers pick the logs of each demo container', async ({ page }) => {
  await open(page, config());
  const root = page.locator('.w-kube-logs'), pod = root.locator('.kl-pod'), container = root.locator('.kl-container');
  await expect(pod).toBeVisible();
  await expect(pod).toHaveValue('');
  await expect(container).toBeHidden();
  await expect(root.locator('.kl-error')).toContainText('Choose a pod');
  await expect(root.locator('.kl-logs')).toBeHidden();

  await pod.selectOption('web-0');
  await expect(container).toBeVisible();
  await expect(container).toHaveValue('');
  await expect(root.locator('.kl-error')).toContainText('Choose a container');
  await expect(root.locator('.kl-logs')).toBeHidden();

  await container.selectOption('sidecar');
  await expect(root.locator('.kl-logs')).toContainText('web-0/sidecar line 1');
  await expect(root.locator('.kl-logs')).toContainText('web-0/sidecar line 3');

  await container.selectOption('app');
  await expect(root.locator('.kl-logs')).toContainText('web-0/app line 1');
  await expect(root.locator('.kl-logs')).not.toContainText('web-0/sidecar');

  await pod.selectOption('api-0');
  await expect(container).toBeHidden();
  await expect(root.locator('.kl-logs')).toContainText('api-0/api line 1');
  await expect(pod).toHaveValue('api-0');
});

test('a selector with one pod loads its logs without a pod picker', async ({ page }) => {
  await open(page, config({ selector: 'app=api' }));
  const root = page.locator('.w-kube-logs');
  await expect(root.locator('.kl-logs')).toContainText('api-0/api line 1');
  await expect(root.locator('.kl-pod')).toBeHidden();
  await expect(root.locator('.kl-container')).toBeHidden();
});

test('a missing kubectl shows the translated error instead of logs', async ({ page }) => {
  await open(page, config());
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    window.fetch = (url, init) => (/\/api\/kube\/pods/.test(String(url))
      ? Promise.resolve(new Response(JSON.stringify({ ok: false, errorKind: 'noKubectl', pods: [] }), { headers: { 'Content-Type': 'application/json' } }))
      : real(url, init));
  });
  const root = page.locator('.w-kube-logs');
  await expect(root.locator('.kl-error')).toContainText('kubectl was not found on the computer', { timeout: 10_000 });
  await expect(root.locator('.kl-logs')).toBeHidden();
  await expect(root.locator('.kl-controls')).toBeHidden();
});

test('a disabled Kubernetes connection shows the translated message', async ({ page }) => {
  await open(page, config({}, { kubernetes: { enabled: false, contexts: ['demo'], namespaces: ['default'] } }));
  const root = page.locator('.w-kube-logs');
  await expect(root.locator('.kl-error')).toContainText('Turn on Kubernetes in Settings');
  await expect(root.locator('.kl-logs')).toBeHidden();
});
