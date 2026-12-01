import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FeedbackService } from './feedback.service';
import { VISIT_STORAGE_KEY, VisitTrackerService } from './visit-tracker.service';

describe('VisitTrackerService: una visita anónima por sesión', () => {
  let feedback: { registerVisit: ReturnType<typeof vi.fn> };

  function create(response = of(undefined)): VisitTrackerService {
    feedback = { registerVisit: vi.fn(() => response) };
    TestBed.configureTestingModule({ providers: [{ provide: FeedbackService, useValue: feedback }] });
    return TestBed.inject(VisitTrackerService);
  }

  beforeEach(() => {
    TestBed.resetTestingModule();
    window.sessionStorage.removeItem(VISIT_STORAGE_KEY);
  });

  afterEach(() => vi.restoreAllMocks());

  it('registra la primera visita y no repite en la misma sesión', () => {
    const tracker = create();

    tracker.track();
    tracker.track();

    expect(feedback.registerVisit).toHaveBeenCalledTimes(1);
    expect(window.sessionStorage.getItem(VISIT_STORAGE_KEY)).toBe('1');
  });

  it('no registra si la sesión ya tiene la marca', () => {
    window.sessionStorage.setItem(VISIT_STORAGE_KEY, '1');
    create().track();

    expect(feedback.registerVisit).not.toHaveBeenCalled();
  });

  it('ignora los errores de la API', () => {
    const tracker = create(throwError(() => new Error('sin conexión')));

    expect(() => tracker.track()).not.toThrow();
  });

  it('evita duplicados en memoria si el almacenamiento está bloqueado', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('bloqueado'); });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('bloqueado'); });
    const tracker = create();

    tracker.track();
    tracker.track();

    expect(feedback.registerVisit).toHaveBeenCalledTimes(1);
  });
});
