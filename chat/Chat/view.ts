import * as AdaptiveCards from 'adaptivecards'
import DOMPurify from 'dompurify'
import { marked } from 'marked'
import type { Backend, Card, Question } from './backend'

const STARTERS = ['What is waiting for me?', 'Which certificates are Invalid, and why?', 'How many certificates are completed this year?', 'Prepare an Excel report of valid and provisional certificates']
const LONGEST = 2000

/** Answers can repeat text from scanned documents, so only plain formatting and https links are kept. Images are removed because loading one can leak data. */
export function safeHtml (markdown: string): string {
  const clean = DOMPurify.sanitize(marked.parse(markdown, { async: false, gfm: true, breaks: true }), {
    ALLOWED_TAGS: ['p', 'br', 'strong', 'em', 'del', 'code', 'pre', 'ul', 'ol', 'li', 'a', 'table', 'thead', 'tbody', 'tr', 'th', 'td', 'h1', 'h2', 'h3', 'h4', 'blockquote', 'hr'], ALLOWED_ATTR: ['href', 'start'], ALLOW_DATA_ATTR: false, ALLOW_ARIA_ATTR: false
  })
  const box = document.createElement('template'); box.innerHTML = clean
  for (const a of box.content.querySelectorAll('a')) {
    if (!isWeb(a.getAttribute('href'))) { a.replaceWith(...a.childNodes); continue }
    a.target = '_blank'; a.rel = 'noopener noreferrer'
  }
  return box.innerHTML
}
const isWeb = (url: string | null | undefined): url is string => { try { return !!url && new URL(url).protocol === 'https:' } catch { return false } }
const open = (url: string | null | undefined): void => { if (isWeb(url)) window.open(url, '_blank', 'noopener,noreferrer') }

/** The chat itself. It knows nothing about Power Apps, so it can be tested in a plain page. */
export class ChatView {
  private readonly log = el('div', 'ewt-log')
  private readonly status = el('div', 'ewt-status')
  private readonly input = el('textarea', 'ewt-input')
  private readonly send = el('button', 'ewt-send', 'Send')
  private readonly fresh = el('button', 'ewt-new', 'New chat')
  private backend: Backend | null = null
  /** Goes up with every new chat, so an answer that arrives late is dropped. */
  private round = 0
  private busy = false

  constructor (private readonly root: HTMLElement) {
    root.classList.add('ewt-chat')
    this.log.setAttribute('role', 'log'); this.log.setAttribute('aria-label', 'Conversation'); this.log.tabIndex = 0
    this.status.setAttribute('role', 'status')
    const label = el('label', 'ewt-hidden', 'Your question'); label.htmlFor = this.input.id = `ewt-q-${Math.random().toString(36).slice(2)}`
    this.input.rows = 2; this.input.maxLength = LONGEST; this.input.placeholder = 'Ask about a certificate, a failed check or a report'
    const row = el('div', 'ewt-row'); row.append(label, this.input, this.send)
    const foot = el('div', 'ewt-foot'); foot.append(el('span', '', 'It cannot approve, reject or edit. Answers can be wrong, so check before you decide.'), this.fresh)
    root.append(this.log, this.status, row, foot)
    this.input.addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); this.submit() } })
    this.send.addEventListener('click', () => { this.submit() })
    this.fresh.addEventListener('click', () => { this.reset(); this.input.focus() })
    this.reset()
  }

  /** Null means a setting is missing. */
  connect (backend: Backend | null): void { this.backend = backend; this.reset() }

  resize (width: number, height: number): void { this.root.style.width = width > 0 ? `${width}px` : '100%'; this.root.style.height = height > 0 ? `${height}px` : '100%' }

  private reset (): void {
    this.round++; this.backend?.forget(); this.log.replaceChildren(); this.setBusy(false)
    if (!this.backend) { this.bubble('agent', 'Assistant', el('p', '', 'The assistant is not set up yet. An Admin needs to fill in its settings.')); this.input.disabled = this.send.disabled = true; return }
    this.bubble('agent', 'Assistant', el('p', '', 'Hello. I can tell you what is waiting, explain failed checks and prepare Excel reports.'))
    const list = el('div', 'ewt-starters')
    for (const s of STARTERS) { const b = el('button', 'ewt-starter', s); b.addEventListener('click', () => { void this.ask({ text: s }, s) }); list.append(b) }
    this.log.append(list)
  }

  private submit (): void {
    const text = this.input.value.trim()
    if (!text || this.busy) return
    this.input.value = ''; void this.ask({ text }, text)
  }

  private async ask (question: Question, shown: string): Promise<void> {
    if (!this.backend || this.busy) return
    const round = this.round; let answered = false
    this.log.querySelector('.ewt-starters')?.remove()
    this.bubble('me', 'You', el('p', '', shown)); this.setBusy(true)
    try {
      for await (const r of this.backend.ask(question)) {
        if (round !== this.round) return
        if (r.kind === 'status') { if (r.text) this.status.textContent = r.text; continue }
        const parts = [...(r.text.trim() ? [html(safeHtml(r.text))] : []), ...r.cards.map(c => this.card(c)).filter(c => c !== null)]
        if (parts.length > 0) { answered = true; this.bubble('agent', 'Assistant', ...parts) }
      }
      if (round === this.round && !answered) this.problem('The assistant did not answer. Please ask again.')
    } catch (e) {
      if (round !== this.round) return
      console.error('EasyWT chat', e); this.problem(explain(e))
    } finally { if (round === this.round) { this.setBusy(false); this.input.focus() } }
  }

  private card (card: Card): HTMLElement | null {
    if (card.contentType === 'application/vnd.microsoft.card.adaptive') {
      const view = new AdaptiveCards.AdaptiveCard()
      view.hostConfig = new AdaptiveCards.HostConfig({ fontFamily: 'inherit' })
      view.onExecuteAction = action => {
        if (action instanceof AdaptiveCards.OpenUrlAction) open(action.url)
        else if (action instanceof AdaptiveCards.SubmitAction) void this.ask({ value: action.data ?? {} }, action.title ?? 'Continue')
      }
      view.parse(withoutImages(card.content)); return view.render() ?? null
    }
    // Sign-in cards carry their address in a button.
    const buttons = (card.content as { text?: string; buttons?: Array<{ title?: string; value?: string }> } | undefined)
    const box = el('div', ''); if (buttons?.text) box.append(el('p', '', buttons.text))
    for (const b of buttons?.buttons ?? []) if (isWeb(b.value)) { const x = el('button', 'ewt-starter', b.title ?? 'Open'); x.addEventListener('click', () => { open(b.value) }); box.append(x) }
    return box.childElementCount > 0 ? box : null
  }

  private problem (text: string): void { this.bubble('agent ewt-problem', 'Problem', el('p', '', text)) }

  private bubble (side: string, who: string, ...parts: HTMLElement[]): void {
    const b = el('div', `ewt-bubble ewt-${side}`); b.append(el('span', 'ewt-who', who), ...parts); this.log.append(b)
    // Long answers start at their first line.
    this.log.scrollTop = Math.max(0, b.offsetTop - this.log.offsetTop - 12)
  }

  private setBusy (on: boolean): void { this.busy = on; this.send.disabled = on; this.input.disabled = false; this.status.textContent = on ? 'Working on it' : ''; this.root.classList.toggle('ewt-busy', on) }
}

function withoutImages (x: unknown): unknown {
  if (Array.isArray(x)) return x.map(withoutImages).filter(i => !['Image', 'ImageSet', 'Media'].includes((i as { type?: string } | null)?.type ?? ''))
  if (x && typeof x === 'object') return Object.fromEntries(Object.entries(x).filter(([k]) => k !== 'backgroundImage' && k !== 'iconUrl').map(([k, v]) => [k, withoutImages(v)]))
  return x
}

export function explain (e: unknown): string {
  const text = e instanceof Error ? `${(e as { errorCode?: string }).errorCode ?? ''} ${e.message}` : String(e)
  if (/popup_window_error|empty_window_error/.test(text)) return 'Your browser blocked the sign-in window. Allow pop-ups for this site and ask again.'
  if (/user_cancelled/.test(text)) return 'Sign-in was closed before it finished. Ask again to retry.'
  if (/AADSTS65001|consent_required|AADSTS90094/.test(text)) return 'An administrator needs to allow the assistant for your organization first.'
  if (/\b403\b|\b401\b|denied/i.test(text)) return 'You do not have access to the assistant. Ask an EasyWT Admin to share it with you.'
  if (/credit|usage limit|\b402\b|\b429\b/i.test(text)) return 'The assistant has reached its usage limit. Ask an EasyWT Admin to check the Copilot Credits.'
  return 'The assistant could not be reached. Please try again in a moment.'
}

function html (inner: string): HTMLElement { const d = el('div', 'ewt-text'); d.innerHTML = inner; return d }
function el<K extends keyof HTMLElementTagNameMap> (tag: K, cls: string, text?: string): HTMLElementTagNameMap[K] {
  const e = document.createElement(tag); if (cls) e.className = cls; if (text) e.textContent = text; if (tag === 'button') (e as HTMLButtonElement).type = 'button'; return e
}
