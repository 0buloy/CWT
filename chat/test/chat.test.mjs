// Opens the chat in a real browser with a made-up assistant. Run: npm test (needs Playwright with Chromium).
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { after, before, beforeEach, test } from 'node:test'
import { build } from 'esbuild'
const { chromium } = createRequire(import.meta.url)('playwright')

let browser, page, script
const css = readFileSync(new URL('../Chat/css/chat.css', import.meta.url), 'utf8')
const card = (...body) => [{ contentType: 'application/vnd.microsoft.card.adaptive', content: { type: 'AdaptiveCard', version: '1.5', body, actions: [{ type: 'Action.OpenUrl', title: 'Connect', url: 'https://example.com/connect' }, { type: 'Action.Submit', title: 'Retry', data: { retry: true } }, { type: 'Action.OpenUrl', title: 'Bad', url: 'javascript:window.hacked=1' }] } }]

before(async () => {
  const out = await build({ stdin: { contents: "export * from './Chat/view'", resolveDir: new URL('..', import.meta.url).pathname }, bundle: true, write: false, format: 'iife', globalName: 'Easy', platform: 'browser' })
  script = out.outputFiles[0].text; browser = await chromium.launch()
})
after(() => browser.close())
beforeEach(async () => {
  page = await (await browser.newContext({ viewport: { width: 900, height: 700 } })).newPage()
  await page.setContent(`<style>${css}</style><div id="c"></div>`); await page.addScriptTag({ content: script })
  await page.evaluate(() => {
    window.asked = []; window.replies = []; window.opened = []; window.open = (...a) => { window.opened.push(a) }
    const backend = { forget () { window.forgot = (window.forgot ?? 0) + 1 }, async * ask (q) { window.asked.push(q); for (const r of window.replies) { if (r.wait) await new Promise(resolve => { window.go = resolve }); else if (r.fail) throw new Error(r.fail); else yield { text: '', cards: [], kind: 'message', ...r } } } }
    window.view = new Easy.ChatView(document.getElementById('c')); window.view.connect(backend); window.view.resize(880, 660)
  })
})
const say = async (replies, text = 'Hi') => { await page.evaluate(r => { window.replies = r }, replies); await page.fill('textarea', text); await page.keyboard.press('Enter') }
const idle = () => page.waitForSelector('.ewt-chat:not(.ewt-busy)')
const last = () => page.locator('.ewt-bubble').last()

test('a question is sent once, with a status while it works', async () => {
  await say([{ kind: 'status', text: 'Searching' }, { wait: true }, { text: 'You have **2** certificates.' }], ' What is waiting? '); await page.waitForFunction(() => window.go)
  assert.equal(await page.textContent('.ewt-status'), 'Searching'); assert.equal(await page.isDisabled('.ewt-send'), true)
  await page.fill('textarea', 'again'); await page.keyboard.press('Enter'); await page.evaluate(() => window.go()); await idle()
  assert.deepEqual(await page.evaluate(() => window.asked), [{ text: 'What is waiting?' }]); assert.equal(await page.inputValue('textarea'), 'again') // kept, not lost
  assert.equal(await last().locator('strong').textContent(), '2'); assert.equal(await page.textContent('.ewt-status'), ''); assert.equal(await page.locator('.ewt-starters').count(), 0)
})
test('starters ask their own text and Shift+Enter adds a line', async () => {
  await page.click('text=What is waiting for me?'); await idle(); assert.deepEqual(await page.evaluate(() => window.asked), [{ text: 'What is waiting for me?' }])
  await page.fill('textarea', 'a'); await page.keyboard.press('Shift+Enter'); await page.keyboard.type('b'); assert.equal(await page.inputValue('textarea'), 'a\nb')
})
test('tables and links show, unsafe content does not', async () => {
  await say([{ text: '| No | Tax |\n|--|--|\n| 1 | PHP 10.00 |\n\n[Report](https://example.com/a%20b.xlsx) [x](javascript:alert(1)) [y](http://example.com) ![p](https://evil.example/?q=1) <img src=x onerror="window.hacked=1"><script>window.hacked=1</script><button>b</button>' }]); await idle()
  assert.equal(await last().locator('td').count(), 2); assert.equal(await last().locator('img, script, button').count(), 0)
  const links = await last().locator('a').evaluateAll(a => a.map(x => [x.getAttribute('href'), x.target, x.rel])); assert.deepEqual(links, [['https://example.com/a%20b.xlsx', '_blank', 'noopener noreferrer']])
  assert.equal(await page.evaluate(() => window.hacked), undefined)
})
test('typed text is never treated as HTML', async () => { await say([{ text: 'ok' }], '<img src=x onerror="window.hacked=1">'); await idle(); assert.equal(await page.locator('.ewt-me img').count(), 0); assert.match(await page.textContent('.ewt-me'), /<img src=x/) })
test('a connection card works, without pictures or unsafe links', async () => {
  await say([{ cards: card({ type: 'TextBlock', text: 'Connect your account' }, { type: 'Image', url: 'https://evil.example/x.png' }) }]); await idle()
  assert.match(await last().textContent(), /Connect your account/); assert.equal(await last().locator('img').count(), 0)
  await page.click('text=Bad'); await page.click('text=Connect >> nth=-1'); assert.deepEqual(await page.evaluate(() => window.opened.map(o => o[0])), ['https://example.com/connect'])
  await page.evaluate(() => { window.replies = [{ text: 'done' }] }); await page.click('text=Retry'); await idle(); assert.deepEqual(await page.evaluate(() => window.asked.at(-1)), { value: { retry: true } })
})
test('a sign-in card opens its address', async () => {
  await say([{ cards: [{ contentType: 'application/vnd.microsoft.card.oauth', content: { text: 'Please sign in', buttons: [{ title: 'Sign in', value: 'https://example.com/in' }, { title: 'No', value: 'x' }] } }] }]); await idle()
  await page.click('text=Sign in >> nth=-1'); assert.deepEqual(await page.evaluate(() => window.opened.map(o => o[0])), ['https://example.com/in']); assert.equal(await last().locator('button').count(), 1)
})
test('New chat drops a late answer and starts a new conversation', async () => {
  await say([{ wait: true }, { text: 'late' }]); await page.waitForFunction(() => window.go); await page.click('text=New chat'); await page.evaluate(() => window.go()); await page.waitForTimeout(50)
  assert.equal(await page.locator('text=late').count(), 0); assert.equal(await page.isDisabled('.ewt-send'), false); assert.ok(await page.evaluate(() => window.forgot) >= 2)
})
test('problems are explained in plain words', async () => {
  for (const [fail, want] of [['AADSTS65001: x', /administrator/], ['HTTP 403', /do not have access/], ['popup_window_error', /blocked the sign-in/], ['out of credits', /usage limit/], ['fetch failed', /could not be reached/]]) { await say([{ fail }]); await idle(); assert.match(await last().textContent(), want) }
  await say([]); await idle(); assert.match(await last().textContent(), /did not answer/)
})
test('without settings it says so and cannot be used', async () => { await page.evaluate(() => window.view.connect(null)); assert.match(await page.textContent('.ewt-log'), /not set up yet/); assert.equal(await page.isDisabled('textarea'), true); await page.evaluate(() => window.view.connect({ forget () {}, async * ask () {} })); assert.equal(await page.isDisabled('textarea'), false) })
test('it fits a narrow screen', async () => {
  await say([{ text: '| Control number | Customer | Status | Scanned |\n|--|--|--|--|\n| 0126-00001 | Sample Payor Corporation | Waiting: Tax Sr. Manager | 5 Jan 2026 |' }]); await idle()
  await page.setViewportSize({ width: 360, height: 640 }); await page.evaluate(() => window.view.resize(344, 620))
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= 360)); if (process.env.SHOT) await page.screenshot({ path: process.env.SHOT + '-narrow.png' })
  await page.setViewportSize({ width: 900, height: 700 }); await page.evaluate(() => window.view.resize(880, 660)); if (process.env.SHOT) await page.screenshot({ path: process.env.SHOT + '-wide.png' })
})
