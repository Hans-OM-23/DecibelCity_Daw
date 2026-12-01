import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { FeedbackService } from './feedback.service';

describe('FeedbackService: encuesta y métricas HEART', () => {
  let service: FeedbackService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [FeedbackService, provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(FeedbackService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('envía la encuesta con credenciales y sin datos de la cuenta ni del reporte', () => {
    service.submitSurvey({ recomendacion: 9, puntuacion: 5, facilidad: 4, volveria: true, comentario: null }).subscribe();

    const request = http.expectOne('/api/feedback');
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBe(true);
    expect(Object.keys(request.request.body).sort()).toEqual(['comentario', 'facilidad', 'puntuacion', 'recomendacion', 'volveria']);
    request.flush(null, { status: 201, statusText: 'Created' });
  });

  it('registra la visita sin cuerpo ni credenciales', () => {
    service.registerVisit().subscribe();

    const request = http.expectOne('/api/visits');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBeNull();
    expect(request.request.withCredentials).toBe(false);
    request.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('consulta las métricas agregadas con el periodo indicado', () => {
    service.getMetrics(7).subscribe();

    const request = http.expectOne((r) => r.url === '/api/metrics/heart');
    expect(request.request.params.get('dias')).toBe('7');
    request.flush({});
  });
});
