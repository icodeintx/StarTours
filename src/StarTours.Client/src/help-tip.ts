import { ChangeDetectionStrategy, Component, ElementRef, input, signal, ViewChild } from '@angular/core';

let nextHelpId = 0;
let activeHelp: HelpTip | null = null;

@Component({
  selector: 'app-help-tip', standalone: true, changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="help-tip" (pointerenter)="show()" (pointerleave)="leave()">
      <button #trigger class="help-tip-button" type="button" [attr.aria-label]="'About ' + label()"
        [attr.aria-describedby]="helpId" (focus)="focusHelp()" (blur)="hide()"
        (click)="$event.stopPropagation(); show()" (keydown.escape)="dismiss($event)">?</button>
      <span #popup class="help-popover" popover="manual" role="tooltip" [id]="helpId">{{ text() }}</span>
    </span>
  `
})
export class HelpTip {
  readonly label = input('');
  readonly text = input('');
  readonly open = signal(false);
  readonly helpId = 'fleet-help-' + ++nextHelpId;
  @ViewChild('trigger') private trigger?: ElementRef<HTMLButtonElement>;
  @ViewChild('popup') private popup?: ElementRef<HTMLElement>;
  private readonly closeOnScroll = () => this.hide();
  private focusTicket = 0;

  focusHelp() {
    const ticket = ++this.focusTicket;
    requestAnimationFrame(() => {
      if (ticket === this.focusTicket && document.activeElement === this.trigger?.nativeElement) this.show();
    });
  }

  show() {
    const tip = this.popup?.nativeElement, button = this.trigger?.nativeElement;
    if (!tip?.isConnected || !button) return;
    if (activeHelp && activeHelp !== this) activeHelp.hide();
    activeHelp = this;
    if (!tip.matches(':popover-open')) tip.showPopover(); this.open.set(true);
    const rect = button.getBoundingClientRect(), size = tip.getBoundingClientRect();
    tip.style.left = Math.max(12, Math.min(rect.left, window.innerWidth - size.width - 12)) + 'px';
    tip.style.top = Math.max(12, rect.bottom + size.height + 12 <= window.innerHeight ? rect.bottom + 8 : rect.top - size.height - 8) + 'px';
    document.addEventListener('scroll', this.closeOnScroll, true);
    window.addEventListener('resize', this.closeOnScroll);
  }
  leave() { if (document.activeElement !== this.trigger?.nativeElement) this.hide(); }
  hide() {
    this.focusTicket++;
    if (activeHelp === this) activeHelp = null;
    const tip = this.popup?.nativeElement;
    if (tip?.isConnected && tip.matches(':popover-open')) tip.hidePopover(); this.open.set(false);
    document.removeEventListener('scroll', this.closeOnScroll, true);
    window.removeEventListener('resize', this.closeOnScroll);
  }
  dismiss(event: Event) { event.preventDefault(); event.stopPropagation(); this.hide(); }
  ngOnDestroy() { this.hide(); }
}
