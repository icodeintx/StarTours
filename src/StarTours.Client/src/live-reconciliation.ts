// Only authoritative reads are queued. Mutations are never replayed by live updates.
export class LiveReconciliation {
  private pending = false;
  private reconnect = false;
  private running = false;
  private generation = 0;
  get waiting() { return this.pending || this.running; }
  request(reconnected = false) { this.pending = true; this.reconnect ||= reconnected; }
  reset() { this.pending = false; this.reconnect = false; this.generation++; }
  async drain(busy: boolean, refresh: (reconnected: boolean) => Promise<void>) {
    if (busy || this.running || !this.pending) return;
    const generation = this.generation;
    const reconnect = this.reconnect;
    this.pending = false; this.reconnect = false;
    this.running = true;
    try { await refresh(reconnect); }
    catch (error) { if (generation === this.generation) this.request(reconnect); throw error; }
    finally { this.running = false; }
  }
}
