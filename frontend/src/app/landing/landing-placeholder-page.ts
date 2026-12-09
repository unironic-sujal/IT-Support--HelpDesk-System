import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { ActivatedRoute } from '@angular/router';

@Component({
  selector: 'app-landing-placeholder-page',
  imports: [MatCardModule],
  template: `
    <mat-card data-testid="landing-card">
      <mat-card-header>
        <mat-card-title data-testid="landing-title-text">{{ title }}</mat-card-title>
      </mat-card-header>
      <mat-card-content>
        <p data-testid="landing-note-text">{{ note }}</p>
      </mat-card-content>
    </mat-card>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPlaceholderPage {
  private readonly data = inject(ActivatedRoute).snapshot.data;

  protected readonly title = String(this.data['title'] ?? '');
  protected readonly note = String(this.data['note'] ?? '');
}