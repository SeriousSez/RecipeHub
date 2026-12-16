import { ChangeDetectionStrategy, Component, Input, OnChanges, OnDestroy, signal, SimpleChanges } from '@angular/core';

@Component({
  selector: 'app-recipe-image',
  templateUrl: './recipe-image.component.html',
  styleUrls: ['./recipe-image.component.css'],
  host: { '[attr.aria-busy]': "state() === 'loading' || state() === 'retrying'" },
  changeDetection: ChangeDetectionStrategy.OnPush,
  standalone: false
})
export class RecipeImageComponent implements OnChanges, OnDestroy {
  @Input() src?: string | null;
  @Input() alt = '';

  readonly state = signal<'loading' | 'loaded' | 'retrying' | 'missing'>('missing');
  private retried = false;
  private retryTimer?: ReturnType<typeof setTimeout>;

  ngOnChanges(changes: SimpleChanges): void {
    if (!changes['src']) return;
    clearTimeout(this.retryTimer);
    this.retried = false;
    this.state.set(this.src?.trim() ? 'loading' : 'missing');
  }

  onError(): void {
    // Native image errors don't expose HTTP status. Give network images one
    // delayed retry at the same cacheable URL. Inline images cannot recover.
    if (this.retried || !/^https?:\/\//i.test(this.src ?? '')) {
      this.state.set('missing');
      return;
    }

    this.retried = true;
    this.state.set('retrying');
    this.retryTimer = setTimeout(() => this.state.set('loading'), 750);
  }

  ngOnDestroy(): void {
    clearTimeout(this.retryTimer);
  }
}
