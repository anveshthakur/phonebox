// The Nothing theme: black glass, a dot-grid backdrop, dot-matrix numerals and graphs.
const { test, expect } = require('@playwright/test');

async function show(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((display) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      display: { idleReturnSec: 0, theme: 'nothing', ...display },
      pages: [{ id: 'theme', title: 'Theme', widgets: [
        { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'chart', type: 'chart', x: 4, y: 0, w: 4, h: 3, options: { metrics: ['cpu'] } },
      ] }] }));
  }, display);
  await page.goto('/panel/');
  await expect(page.locator('.w-chart canvas')).toBeVisible();
}

test('the Nothing theme reaches <html> and draws its dot grid and red accent', async ({ page }) => {
  await show(page);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'nothing');
  await expect(page.locator('body')).toHaveAttribute('data-theme', 'nothing');
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent'))).toBe('rgb(215, 25, 33)');
  expect(await page.evaluate(() => getComputedStyle(document.body, '::before').backgroundImage)).toContain('radial-gradient');
});

test('the Nothing theme draws charts as a dot matrix instead of stroked lines', async ({ page }) => {
  await show(page);
  const drawn = await page.evaluate(async () => {
    const { chart } = await import('/panel/main.js');
    const order = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '',
      clearRect() {}, beginPath() {}, arc() { order.push('arc'); },
      fill() { order.push('fill'); }, stroke() { order.push('stroke'); },
    };
    const canvas = { clientWidth: 200, clientHeight: 100, getContext: () => context };
    chart(canvas, [{ data: [20, 40, 60, 30], color: '#f2f2f2', max: 100 }]);
    return { arcs: order.filter((x) => x === 'arc').length, strokes: order.filter((x) => x === 'stroke').length };
  });
  expect(drawn.strokes).toBe(0);
  expect(drawn.arcs).toBeGreaterThan(20);
});
