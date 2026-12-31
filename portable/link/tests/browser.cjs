// Run with a local Chromium installation, playwright-core and Python/OpenCV.
// The executable runs in loopback-only mode. No LAN access is necessary.
const { chromium } = require('playwright-core');
const { spawn, execFileSync } = require('node:child_process');
const { once } = require('node:events');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const exe = process.argv[2],
  out = process.argv[3];
if (!exe || !out) throw new Error('usage: node tests/browser.cjs <exe> <screenshot-dir>');
fs.mkdirSync(out, { recursive: true });
const child = spawn(exe, ['-no-browser', '-loopback'], { windowsHide: true });
const endpoint = new Promise((ok, bad) => {
  let log = '';
  child.stdout.on('data', (chunk) => {
    log += chunk;
    const m = log.match(/http:\/\/127.0.0.1:\d+\/#owner=[A-Za-z0-9_-]{32}/);
    if (m) ok(m[0]);
  });
  child.on('exit', () => bad(new Error('server exited')));
  child.on('error', bad);
});
let browser;
const errors = [];
const shot = (page, name) => page.screenshot({ path: path.join(out, name + '.png'), fullPage: true });
async function client(width, height, url) {
  const c = await browser.newContext({
    viewport: { width, height },
    hasTouch: width < 600,
    acceptDownloads: true,
  });
  const p = await c.newPage();
  p.setDefaultTimeout(6500);
  p.on('pageerror', (error) => errors.push(error.message));
  p.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(msg.text().split('http://')[0]);
  });
  await p.goto(url);
  return p;
}
async function checkWidth(p) {
  assert(
    await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
    'horizontal overflow'
  );
}
async function join(owner, url, i, code) {
  const p = await client(i === 2 ? 320 : 390, 812, url);
  await p.fill('#guestName', '玩家' + i);
  if (code) await p.fill('#code', code);
  if (i === 1) await shot(p, 'guest');
  await p.click('#apply');
  await p.waitForSelector('#check');
  const check = await p.textContent('#check');
  const ask = owner.locator('#requests .row', { hasText: '玩家' + i });
  await ask.waitFor();
  assert((await ask.textContent()).includes(check));
  await ask.getByText('同意').click();
  await p.waitForSelector('#arena');
  await checkWidth(p);
  return p;
}
async function send(from, to, filename, recipient) {
  await from.click('[data-view="files"]');
  await to.click('[data-view="files"]');
  await from.selectOption('#recipient', { label: recipient });
  const buf = Buffer.alloc(1024 * 1024 + 151, 213);
  const picking = from.waitForEvent('filechooser');
  await from.click('#choose');
  await (
    await picking
  ).setFiles({
    name: filename,
    mimeType: 'application/octet-stream',
    buffer: buf,
  });
  const file = to.locator('.transfer:not(.finished) a');
  await file.waitFor();
  const got = to.waitForEvent('download');
  await file.click();
  const download = await got;
  assert.equal(download.suggestedFilename(), filename);
  assert.equal(await download.failure(), null);
  assert(buf.equals(fs.readFileSync(await download.path())));
  await from.waitForSelector('.transfer:first-child.finished');
  await to.waitForSelector('.transfer:first-child.finished');
}
(async () => {
  const ownerURL = await endpoint;
  browser = await chromium.launch({ executablePath: process.env.CHROME_BIN, headless: true });
  const h = await client(1280, 820, ownerURL);
  await h.waitForSelector('#create');
  await shot(h, 'start');
  await h.click('#openRoom');
  await h.waitForSelector('#qr[src]');
  await shot(h, 'lobby');
  const qr = await h.locator('#qr').getAttribute('src');
  await h.click('#zoomQR');
  await h.waitForSelector('#largeQR');
  assert.equal(await h.locator('#largeQR').getAttribute('src'), qr);
  await shot(h, 'zoom');
  const address = execFileSync(
    'python',
    [
      '-c',
      'import cv2, numpy as np, sys; print(cv2.QRCodeDetector().detectAndDecode(cv2.imdecode(np.frombuffer(sys.stdin.buffer.read(), np.uint8),1))[0])',
    ],
    { input: Buffer.from(qr.split(',')[1], 'base64') }
  )
    .toString()
    .trim();
  assert.match(address, /^http:\/\/127\.0\.0\.1:\d+\/#join=[a-zA-Z0-9_-]{32}$/);
  const a = await join(h, address, 1);
  assert(!(await h.isVisible('#largeQR')));
  const code = (await h.textContent('#digits')).replace(/ /g, '');
  const b = await join(h, address.split('#')[0], 2, code);
  const c = await join(h, address, 3);
  await h.locator('#count', { hasText: '4' }).waitFor();
  console.log('QR decoded, 3 isolated guest contexts admitted (QR + PIN)');
  await h.click('#enterGame');
  await h.click('#play');
  await a.waitForSelector('#gameAction', { state: 'hidden' });
  await shot(h, 'play');
  await shot(b, 'narrow');
  const area = await a.locator('#sky').boundingBox();
  await a.touchscreen.tap(area.x + area.width / 2, area.y + area.height / 2);
  await h.locator('#ranking b', { hasText: '1' }).waitFor();
  await c.locator('#ranking b', { hasText: '1' }).waitFor();
  assert.match(await h.textContent('#ranking span'), /玩家1/);
  await b.reload();
  await b.waitForSelector('#arena');
  assert.equal(await b.textContent('#ranking b'), '1');
  await h.click('#reset');
  await a.locator('#gameTitle', { hasText: '获胜' }).waitFor();
  await shot(a, 'result');
  await h.reload();
  await h.waitForSelector('#enterGame');
  await h.click('#enterGame');
  await h.locator('#gameTitle', { hasText: '玩家1 获胜' }).waitFor();
  await shot(h, 'host-result');
  console.log('Touch, score authority, page reload, resume and result passed');
  await send(h, a, '伊布-作品.zip', '玩家1 · 2 号');
  await send(a, h, '联机测试.bin', '房主 · 1 号');
  await shot(h, 'files');
  console.log('Bidirectional downloads match, including Unicode filenames');
  const picking = h.waitForEvent('filechooser');
  await h.click('#choose');
  const pending = await picking;
  await a.click('#leave');
  await a.click('#confirm');
  await h.locator('#count', { hasText: '3' }).waitFor();
  assert(await h.isDisabled('#choose'));
  await pending.setFiles({ name: 'cancel.txt', mimeType: 'text/plain', buffer: Buffer.from('x') });
  await h.locator('#toast', { hasText: '对方已离开' }).waitFor();
  assert.equal(await b.locator('.transfer').count(), 0);
  assert.equal(await c.locator('.transfer').count(), 0);
  assert.equal(await c.textContent('#gameTitle'), '玩家1 获胜');
  console.log('Departure during file selection prevented retargeting and preserved the result');
  await h.click('[data-view="lobby"]');
  await h.click('#leave');
  await h.click('#confirm');
  await h.waitForSelector('#create');
  await b.waitForSelector('#join');
  assert.equal(await h.locator('#transfers .transfer').count(), 0);
  assert.deepEqual(errors, []);
  console.log('Room closed without browser errors');
})()
  .catch(async (e) => {
    console.error(e.message, errors);
    if (browser)
      for (const [i, c] of browser.contexts().entries())
        await shot(c.pages()[0], 'error' + i).catch(() => {});
    process.exitCode = 1;
  })
  .finally(async () => {
    await browser?.close();
    if (child.exitCode == null) {
      child.kill();
      await once(child, 'exit').catch(() => {});
    }
  });
