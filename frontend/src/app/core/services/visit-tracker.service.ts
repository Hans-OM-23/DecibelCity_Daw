import { inject, Injectable } from '@angular/core';
import { FeedbackService } from './feedback.service';

export const VISIT_STORAGE_KEY = 'decibelcity_visit_registered';

/**
 * Registra una visita anónima por sesión del navegador (variable TV de la tasa de conversión HEART).
 * No envía datos del navegador ni de la cuenta; un fallo se ignora y no afecta a la interfaz.
 */
@Injectable({ providedIn: 'root' })
export class VisitTrackerService {
  private readonly feedback = inject(FeedbackService);
  private registeredInMemory = false;

  track(): void {
    if (this.alreadyRegistered()) return;
    this.markRegistered();
    this.feedback.registerVisit().subscribe({ error: () => undefined });
  }

  private alreadyRegistered(): boolean {
    if (this.registeredInMemory) return true;
    try {
      return typeof window !== 'undefined' && window.sessionStorage.getItem(VISIT_STORAGE_KEY) === '1';
    } catch {
      return false;
    }
  }

  private markRegistered(): void {
    this.registeredInMemory = true;
    try {
      if (typeof window !== 'undefined') window.sessionStorage.setItem(VISIT_STORAGE_KEY, '1');
    } catch {
      // Almacenamiento bloqueado: la marca en memoria evita duplicados mientras la aplicación siga abierta.
    }
  }
}
