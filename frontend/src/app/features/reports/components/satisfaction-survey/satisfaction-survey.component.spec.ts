import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { FeedbackService } from '../../../../core/services/feedback.service';
import { SatisfactionSurveyComponent } from './satisfaction-survey.component';

describe('SatisfactionSurveyComponent: encuesta HEART tras el reporte', () => {
  let fixture: ComponentFixture<SatisfactionSurveyComponent>;
  let feedback: { submitSurvey: ReturnType<typeof vi.fn> };

  function setup(response: Observable<unknown>): HTMLElement {
    feedback = { submitSurvey: vi.fn(() => response) };
    TestBed.configureTestingModule({
      imports: [SatisfactionSurveyComponent],
      providers: [{ provide: FeedbackService, useValue: feedback }],
    });
    fixture = TestBed.createComponent(SatisfactionSurveyComponent);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  function choose(el: HTMLElement, name: string, index: number): void {
    const input = el.querySelectorAll<HTMLInputElement>(`input[name="${name}"]`)[index];
    input.checked = true;
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  beforeEach(() => TestBed.resetTestingModule());

  it('explica que es anónima y no permite enviar sin las tres preguntas obligatorias', () => {
    const el = setup(of(undefined));

    expect(el.textContent).toContain('no se vincula a tu reporte ni a tu cuenta');
    expect(el.querySelectorAll('input[name="recomendacion"]').length).toBe(11);
    expect(el.querySelectorAll('input[name="puntuacion"]').length).toBe(5);
    const submit = el.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(submit.disabled).toBe(true);

    choose(el, 'puntuacion', 4);
    expect(submit.disabled).toBe(true);
    choose(el, 'facilidad', 3);
    expect(submit.disabled).toBe(true);
    choose(el, 'recomendacion', 10);
    expect(submit.disabled).toBe(false);
  });

  it('envía puntuaciones, intención de volver y comentario recortado, y agradece', () => {
    const el = setup(of(undefined));
    choose(el, 'recomendacion', 9);
    choose(el, 'puntuacion', 4);
    choose(el, 'facilidad', 2);
    choose(el, 'volveria', 0);
    fixture.componentInstance.setComment('  Muy útil  ');
    fixture.detectChanges();

    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    expect(feedback.submitSurvey).toHaveBeenCalledWith({ recomendacion: 9, puntuacion: 5, facilidad: 3, volveria: true, comentario: 'Muy útil' });
    expect(el.querySelector('[role="status"]')?.textContent).toContain('Gracias por tu opinión');
  });

  it('muestra un error accesible si la API falla y permite omitir', () => {
    const el = setup(throwError(() => new Error('fallo')));
    choose(el, 'recomendacion', 0);
    choose(el, 'puntuacion', 0);
    choose(el, 'facilidad', 0);

    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('No pudimos registrar tu opinión');

    el.querySelector<HTMLButtonElement>('button[type="button"]')!.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Encuesta omitida');
  });

  it('limita el comentario a 300 caracteres', () => {
    setup(of(undefined));
    fixture.componentInstance.setComment('a'.repeat(320));
    expect(fixture.componentInstance.comentario().length).toBe(300);
    expect(fixture.componentInstance.remaining()).toBe(0);
  });
});
