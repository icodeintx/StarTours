# Dealer bargaining

Each offer allows up to three counteroffers. Good proposals can be accepted immediately; unreasonable proposals receive a bounded counteroffer. An accepted proposal ends bargaining on that offer and still requires explicit trade confirmation.

If the third proposal is refused, the dealer says: "That's my final price." The final quoted total remains available for confirmation. The pilot may instead walk away and request one fresh negotiation on that product. A second refused negotiation starts a five-minute pause in bargaining.

The pause belongs to the pilot, planet, and commodity, regardless of quantity. Other pilots, products, and planets are unaffected. During the pause the pilot can still request current prices and complete a trade at the quoted price. Requests do not extend the pause. Once five minutes pass, a fresh offer restores normal bargaining and clears the refusal count. Ordinary trades do not erase refusal history.

The response shows when bargaining resumes, using the browser's local time. Refreshing, changing stations, leaving and returning, and restarting the server do not clear a pause. A new universe starts fresh bargaining history.

## Price changes and retries

A market change is separate from dealer refusal. The message identifies changed prices or availability and asks for a fresh offer; the client releases that stale negotiation. Invalid proposals, expired offers, superseded negotiations, and market changes never add refusals.

Counteroffer decisions are persisted atomically. Retrying the last identical counteroffer returns its existing decision without another refusal or an extended pause. Tokens from an older round or a replaced negotiation cannot advance the current negotiation. Uncertain network failures preserve the original token and proposal for an explicit retry. Counteroffers never settle credits or cargo.

## Existing saves

Schema 9 adds per-pilot dealer state. Existing saves receive a verified SQLite snapshot before the transactional upgrade. No universe reset is needed; accounts, cargo, credits, markets, and discovery remain intact. Restart the server to load the update, then refresh the browser. Offers issued before the update may require replacement before bargaining.

## Validation

Both builds pass, with 201 backend cases and 60 client tests. Coverage includes buy and sell refusals, duplicate counteroffers, five-minute expiry, ordinary trading during pauses, pilot/product/planet isolation, travel and restart persistence, resets, stale-market handling, and schema-8 upgrade preservation. An authenticated HTTP smoke also passed the refusal, duplicate, restart, persistent pause, and quoted-price purchase flow against a disposable save. The full rendered browser journey was not rerun for this update.
