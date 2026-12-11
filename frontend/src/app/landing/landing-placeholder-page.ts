import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { Icon } from '../shared/ui/icon';

/** Stand-in for a role's home screen until its real page ships. */
@Component({
  selector: 'app-landing-placeholder-page',
  imports: [Icon],
  template: `
    <section class="card mx-auto flex max-w-xl flex-col items-center gap-gutter-sm p-gutter-xl text-center animate-enter" data-testid="landing-card">
      <div class="flex h-12 w-12 items-center justify-center rounded-full bg-surface-variant text-primary">
        <app-icon name="pending_actions" [size]="24" />
      </div>
      <h1 class="font-headline text-headline-md text-on-surface" data-testid="landing-title-text">{{ title }}</h1>
      <p class="font-body text-body-md text-on-surface-variant" data-testid="landing-note-text">{{ note }}</p>
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPlaceholderPage {
  private readonly data = inject(ActivatedRoute).snapshot.data;

  protected readonly title = String(this.data['title'] ?? '');
  protected readonly note = String(this.data['note'] ?? '');
}
