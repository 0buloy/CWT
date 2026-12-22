import { type Config, CopilotBackend } from './backend'
import type { IInputs, IOutputs } from './generated/ManifestTypes'
import { ChatView } from './view'

export class Chat implements ComponentFramework.StandardControl<IInputs, IOutputs> {
  private view!: ChatView
  private known = ''

  public init (context: ComponentFramework.Context<IInputs>, _notify: () => void, _state: ComponentFramework.Dictionary, container: HTMLDivElement): void {
    context.mode.trackContainerResize(true); this.view = new ChatView(container); this.updateView(context)
  }

  public updateView (context: ComponentFramework.Context<IInputs>): void {
    this.view.resize(context.mode.allocatedWidth, context.mode.allocatedHeight)
    const read = (p: ComponentFramework.PropertyTypes.StringProperty): string => (p.raw ?? '').trim(); const p = context.parameters
    const config: Config = { clientId: read(p.clientId), tenantId: read(p.tenantId), environmentId: read(p.environmentId), agent: read(p.agent), email: read(p.email) }
    // Power Apps calls this often. A new connection would lose the conversation.
    const now = JSON.stringify(config); if (now === this.known) return
    this.known = now; this.view.connect(config.clientId && config.tenantId && config.environmentId && config.agent ? new CopilotBackend(config) : null)
  }

  public getOutputs (): IOutputs { return {} }
  public destroy (): void { this.view.connect(null) }
}
