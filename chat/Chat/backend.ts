import { type IPublicClientApplication, InteractionRequiredAuthError, PublicClientApplication } from '@azure/msal-browser'
import type { Activity } from '@microsoft/agents-activity'
import { ConnectionSettings, CopilotStudioClient } from '@microsoft/agents-copilotstudio-client'

export interface Config { clientId: string; tenantId: string; environmentId: string; agent: string; email: string }

/** What the person sends: typed text, or the values of a card button. */
export type Question = { text: string } | { value: unknown }
export interface Card { contentType: string; content?: unknown }
export interface Reply { kind: 'status' | 'message'; text: string; cards: Card[] }

export interface Backend {
  /** Must be called straight from a click or key press, so the browser allows a sign-in window. */
  ask (question: Question): AsyncGenerator<Reply>
  /** The next question starts a new conversation. */
  forget (): void
}

/** Talks to the published assistant as the signed-in person. Nothing is sent until the first question, so opening the screen costs no credits. */
export class CopilotBackend implements Backend {
  private readonly settings: ConnectionSettings
  private readonly scopes: string[]
  private app?: Promise<IPublicClientApplication>
  private conversation = ''

  constructor (private readonly config: Config) {
    this.settings = new ConnectionSettings({ appClientId: config.clientId, tenantId: config.tenantId, environmentId: config.environmentId, agentIdentifier: config.agent })
    this.scopes = [CopilotStudioClient.scopeFromSettings(this.settings)]
  }

  forget (): void { this.conversation = '' }

  async * ask (question: Question): AsyncGenerator<Reply> {
    const client = new CopilotStudioClient(this.settings, await this.token())
    if (!this.conversation) {
      this.conversation = (await client.startConversationWithResponse(false)).conversationId
      if (!this.conversation) throw new Error('No conversation was returned.')
    }
    // The client only sends this on, so a plain object is enough.
    const activity = { type: 'message', ...question } as unknown as Activity
    for await (const a of client.executeStreaming(activity, this.conversation)) {
      if (a.type === 'message') yield { kind: 'message', text: a.text ?? '', cards: (a.attachments ?? []) as Card[] }
      else if (a.type === 'typing') yield { kind: 'status', text: informative(a) ? a.text ?? '' : '', cards: [] }
    }
  }

  private async token (): Promise<string> {
    this.app ??= PublicClientApplication.createPublicClientApplication({
      auth: { clientId: this.config.clientId, authority: `https://login.microsoftonline.com/${encodeURIComponent(this.config.tenantId)}`, redirectUri: window.location.origin },
      cache: { cacheLocation: 'sessionStorage' }
    })
    const app = await this.app.catch((e: unknown) => { this.app = undefined; throw e })
    const loginHint = this.config.email || undefined
    const account = app.getAllAccounts().find(a => !loginHint || a.username.toLowerCase() === loginHint.toLowerCase())
    try {
      return (account ? await app.acquireTokenSilent({ scopes: this.scopes, account }) : await app.ssoSilent({ scopes: this.scopes, loginHint })).accessToken
    } catch (e) {
      if (!(e instanceof InteractionRequiredAuthError) && account) throw e
      return (await app.acquireTokenPopup({ scopes: this.scopes, loginHint })).accessToken
    }
  }
}

/** The assistant sends short notes such as "Searching" while it works. Parts of the answer are not shown until it is complete. */
function informative (a: Activity): boolean {
  const kind = (a.channelData as { streamType?: string } | undefined)?.streamType ?? (a.entities?.find(e => e.type === 'streaminfo') as { streamType?: string } | undefined)?.streamType
  return kind === 'informative'
}
