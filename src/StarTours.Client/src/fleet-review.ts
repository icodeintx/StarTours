import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

@Component({
  selector: 'app-fleet-review', standalone: true, changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (summary() || feedback()) {
      <div class="fleet-review" [class.fleet-review-error]="failed()" [class.fleet-review-complete]="!summary() && !failed()">
        @if (summary()) {
          <h4>Review order</h4><p>{{ summary() }}</p>
        }
        @if (feedback()) { <p [attr.role]="failed() ? 'alert' : 'status'">{{ feedback() }}</p> }
        @if (summary()) {
          <div class="fleet-review-actions">
            <button class="flight-button" (click)="confirmOrder.emit()" [disabled]="busy()">{{ busy() ? 'Saving order…' : pending() ? 'Retry same fleet order' : 'Confirm fleet order' }}</button>
            <button (click)="cancelOrder.emit()" [disabled]="busy() || pending()">Cancel</button>
          </div>
          @if (pending() && !busy()) { <p class="market-help">The result is uncertain. Retrying uses the same order and cannot charge twice.</p> }
        }
      </div>
    }
  `
})
export class FleetReview {
  readonly summary = input('');
  readonly feedback = input('');
  readonly failed = input(false);
  readonly busy = input(false);
  readonly pending = input(false);
  readonly confirmOrder = output<void>();
  readonly cancelOrder = output<void>();
}
