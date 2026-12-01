import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, timeout } from 'rxjs';
import { HeartMetrics, SatisfactionSurvey } from '../interfaces/heart.interface';
import { API_BASE_URL } from './noise-api.service';

/** Encuesta de satisfacción y métricas HEART. */
@Injectable({ providedIn: 'root' })
export class FeedbackService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  /** Envía la encuesta anónima; la API exige una sesión vigente, pero no la vincula a la cuenta. */
  submitSurvey(survey: SatisfactionSurvey): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/feedback`, survey, { withCredentials: true }).pipe(timeout(12000));
  }

  /** Registra una visita anónima (sin cuerpo ni credenciales). */
  registerVisit(): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/visits`, null).pipe(timeout(8000));
  }

  /** Métricas agregadas de los últimos días (7–365). */
  getMetrics(dias = 30): Observable<HeartMetrics> {
    return this.http.get<HeartMetrics>(`${this.baseUrl}/metrics/heart`, { params: { dias } }).pipe(timeout(12000));
  }
}
