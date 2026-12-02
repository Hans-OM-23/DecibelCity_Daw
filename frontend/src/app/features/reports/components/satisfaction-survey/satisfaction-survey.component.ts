import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FeedbackService } from '../../../../core/services/feedback.service';

type SurveyState = 'idle' | 'sending' | 'sent' | 'skipped';

/** Encuesta breve tras enviar un reporte (HEART: Happiness). Anónima: no se vincula al reporte ni a la cuenta. */
@Component({
  selector: 'app-satisfaction-survey',
  standalone: true,
  templateUrl: './satisfaction-survey.component.html',
  styleUrl: './satisfaction-survey.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SatisfactionSurveyComponent {
  private readonly feedback = inject(FeedbackService);
  private readonly destroyRef = inject(DestroyRef);

  readonly scale = [1, 2, 3, 4, 5] as const;
  readonly npsScale = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10] as const;
  readonly maxComment = 300;

  readonly recomendacion = signal<number | null>(null);
  readonly puntuacion = signal<number | null>(null);
  readonly facilidad = signal<number | null>(null);
  readonly volveria = signal<boolean | null>(null);
  readonly comentario = signal('');
  readonly state = signal<SurveyState>('idle');
  readonly error = signal('');

  readonly remaining = computed(() => this.maxComment - this.comentario().length);
  readonly canSubmit = computed(() =>
    this.recomendacion() !== null && this.puntuacion() !== null && this.facilidad() !== null && this.remaining() >= 0 && this.state() !== 'sending');

  setComment(value: string): void {
    this.comentario.set(value.slice(0, this.maxComment));
  }

  submit(event: Event): void {
    event.preventDefault();
    if (!this.canSubmit()) {
      this.error.set('Responde las tres preguntas obligatorias: recomendación, satisfacción y facilidad.');
      return;
    }

    this.state.set('sending');
    this.error.set('');
    const comentario = this.comentario().trim();
    this.feedback.submitSurvey({
      recomendacion: this.recomendacion()!,
      puntuacion: this.puntuacion()!,
      facilidad: this.facilidad()!,
      volveria: this.volveria(),
      comentario: comentario ? comentario : null,
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.state.set('sent'),
        error: () => {
          this.state.set('idle');
          this.error.set('No pudimos registrar tu opinión. Puedes intentarlo nuevamente u omitir la encuesta.');
        },
      });
  }

  skip(): void {
    this.state.set('skipped');
  }
}
