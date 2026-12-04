export interface RoutePreview {
  gameId: string; origin: number; destination: number; sectors: number[]; jumpCount: number;
  energyCost: number; availableEnergy: number; requiresLaunch: boolean; hullId: string;
}
export interface TravelState {
  gameId: string; sector: { number: number }; landed: boolean; energy: number;
  ship: { hullId: string; jumpEnergy: number };
}
export interface TravelTransport<T extends TravelState> {
  state(): Promise<T>;
  launch(state: T): Promise<T>;
  jump(state: T, destination: number): Promise<T>;
  pause(): Promise<void>;
}
export interface TravelResult { status: 'arrived' | 'cancelled' | 'stopped'; message: string; }

// No transport operation is retried after an uncertain result. The caller reconciles state on failure.
export async function travelRoute<T extends TravelState>(route: RoutePreview, transport: TravelTransport<T>,
  cancelled: () => boolean, update: (state: T, jumps: number) => void): Promise<TravelResult> {
  const stop = (message: string): TravelResult => ({ status: 'stopped', message });
  const cancel = (): TravelResult => ({ status: 'cancelled', message: 'Auto-navigation cancelled. Your last completed move is saved.' });
  if (cancelled()) return cancel();
  let state = await transport.state();
  const valid = (value: T, sector: number) => value.gameId === route.gameId && value.sector.number === sector && value.ship.hullId === route.hullId;
  update(state, 0);
  if (!valid(state, route.origin)) return stop('Your ship, location, or universe changed. Preview a new route.');
  if (cancelled()) return cancel();
  if (route.jumpCount === 0) return { status: 'arrived', message: 'You are already in sector 1.' };
  if (state.landed) {
    if (!route.requiresLaunch) return stop('Your landing status changed. Preview a new route.');
    if (state.energy < state.ship.jumpEnergy) return stop('Not enough energy to begin the route. Your ship remains landed.');
    state = await transport.launch(state);
    update(state, 0);
    if (!valid(state, route.origin) || state.landed) return stop('Launch did not leave your ship ready at the expected sector.');
  }
  for (let index = 1; index < route.sectors.length; index++) {
    if (cancelled()) return cancel();
    state = await transport.state();
    update(state, index - 1);
    if (cancelled()) return cancel();
    if (!valid(state, route.sectors[index - 1]) || state.landed)
      return stop('Your ship, location, landing status, or universe changed. Preview a new route.');
    if (state.energy < state.ship.jumpEnergy) return stop('Auto-navigation stopped: insufficient energy. Preview another route after energy recovers.');
    state = await transport.jump(state, route.sectors[index]);
    update(state, index);
    if (!valid(state, route.sectors[index]) || state.landed) return stop('Navigation state changed unexpectedly. Travel stopped.');
    if (index < route.sectors.length - 1) await transport.pause();
  }
  return { status: 'arrived', message: 'Arrived in sector 1. Land on Terra to trade or visit the shipyard.' };
}
