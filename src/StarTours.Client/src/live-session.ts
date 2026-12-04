import { LiveReconciliation } from './live-reconciliation';

export interface LiveIdentity { pilotId: string; gameId: string; sector: number; }
export interface LiveHint { gameId: string; kind: 'pilot' | 'market' | 'presence'; }
export interface LivePresence { gameId: string; sector: number; pilots: string[]; }
export interface HubLink {
  readonly state: string;
  start(): Promise<void>;
  stop(): Promise<void>;
  invoke<T>(method: string, ...args: unknown[]): Promise<T>;
  on(method: string, callback: (hint: LiveHint) => void): void;
  onreconnecting(callback: () => void): void;
  onreconnected(callback: () => void): void;
  onclose(callback: () => void): void;
}
interface LiveHooks {
  busy(): boolean;
  validate(): Promise<string | null>;
  refresh(reconnected: boolean): Promise<void>;
  interrupted(): void;
  status(value: string): void;
  presence(value: LivePresence | null): void;
}

// SignalR carries invalidations only. All reconciliation goes through authenticated
// HTTP reads; this controller has no path that can replay a game mutation.
export class LiveSession {
  private link: HubLink | null = null;
  private identity: LiveIdentity | null = null;
  private readonly queue = new LiveReconciliation();
  private generation = 0;
  private running = false;
  private heartbeatAt = 0;
  private retryAt = 0;
  private fallbackAt = 0;
  private ready = false;
  constructor(private readonly create: () => HubLink, private readonly hooks: LiveHooks,
    private readonly now: () => number = Date.now) {}

  wake() { this.heartbeatAt = 0; this.retryAt = 0; }
  invalidate(reconnected = false) { this.queue.request(reconnected); }
  interrupt() {
    this.ready = false; this.queue.request(true);
    this.hooks.presence(null); this.hooks.status('Reconnecting'); this.hooks.interrupted();
  }
  stop() {
    this.generation++;
    const link = this.link;
    this.link = null; this.identity = null; this.ready = false;
    this.queue.reset(); this.heartbeatAt = 0; this.retryAt = 0; this.fallbackAt = 0;
    if (link) void link.stop().catch(() => {});
    this.hooks.presence(null); this.hooks.status('Offline');
  }
  async tick(identity: LiveIdentity | null) {
    if (!identity) { if (this.identity) this.stop(); return; }
    if (this.identity?.pilotId !== identity.pilotId || this.identity?.gameId !== identity.gameId) {
      this.stop(); this.identity = { ...identity }; this.hooks.status('Connecting');
    }
    if (this.identity!.sector !== identity.sector) {
      this.identity = { ...identity }; this.heartbeatAt = 0; this.hooks.presence(null);
    }
    if (this.running) return;
    this.running = true;
    const generation = this.generation;
    const current = () => generation === this.generation;
    try {
      try {
        if (this.now() >= this.heartbeatAt) {
          this.heartbeatAt = this.now() + 15_000;
          if (await this.hooks.validate() !== identity.pilotId) {
            if (current()) this.stop();
            return;
          }
          if (!current()) return;
          if (!this.link && this.now() >= this.retryAt) this.attach(generation);
          const link = this.link;
          if (link?.state === 'Disconnected' && this.now() >= this.retryAt) {
            this.retryAt = this.now() + 5000;
            await timeout(link.start());
            if (!current()) return;
            this.queue.request(true);
          }
          if (link?.state === 'Connected') {
            const presence = await timeout(link.invoke<LivePresence>('Watch', identity.pilotId, identity.gameId));
            if (!current()) return;
            if (presence.gameId !== identity.gameId) throw new Error('game_changed');
            this.hooks.presence(presence); this.ready = true;
          }
        }
      } catch {
        if (!current()) return;
        this.interrupt();
        const link = this.link;
        // Retire this connection, including its callbacks, before a later attempt.
        this.link = null;
        if (link) void link.stop().catch(() => {});
        this.retryAt = this.now() + 5000;
        this.heartbeatAt = this.retryAt;
      }
      if (!current()) return;
      // Missed hints, market replenishment, and offline resets are reconciled even
      // if live delivery is unavailable. Heartbeats continue while commands run.
      if (this.now() >= this.fallbackAt) {
        this.fallbackAt = this.now() + 15_000;
        this.queue.request();
      }
      await this.queue.drain(this.hooks.busy(), async reconnected => {
        if (!current()) return;
        await this.hooks.refresh(reconnected);
      });
      if (current() && this.ready && !this.queue.waiting && this.link?.state === 'Connected') this.hooks.status('Live');
    } catch {
      if (current()) { this.interrupt(); this.fallbackAt = this.now() + 15_000; }
    } finally { this.running = false; }
  }
  private attach(generation: number) {
    const link = this.create(); this.link = link;
    const current = () => generation === this.generation && this.link === link;
    link.on('Changed', hint => {
      if (!current() || hint.gameId !== this.identity?.gameId) return;
      if (hint.kind === 'presence') this.heartbeatAt = 0;
      else if (hint.kind === 'pilot' || hint.kind === 'market') this.queue.request();
    });
    link.onreconnecting(() => { if (current()) this.interrupt(); });
    link.onreconnected(() => {
      if (!current()) return;
      this.heartbeatAt = 0; this.queue.request(true); this.hooks.status('Syncing');
    });
    link.onclose(() => {
      if (!current()) return;
      this.interrupt(); this.retryAt = this.now() + 5000; this.heartbeatAt = this.retryAt;
    });
  }
}

async function timeout<T>(work: Promise<T>): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  try {
    return await Promise.race([work, new Promise<never>((_, reject) => {
      timer = setTimeout(() => reject(new Error('Live connection timed out.')), 15_000);
    })]);
  } finally { clearTimeout(timer); }
}
