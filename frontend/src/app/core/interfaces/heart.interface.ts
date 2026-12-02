/** Encuesta anónima de satisfacción (HEART: Happiness). No se relaciona con la cuenta ni con el reporte. */
export interface SatisfactionSurvey {
  recomendacion: number;
  puntuacion: number;
  facilidad: number;
  volveria: boolean | null;
  comentario: string | null;
}

/** Diez métricas HEART que devuelve GET /api/metrics/heart (fórmulas de la guía del curso). */
export interface HeartMetrics {
  dias: number;
  happiness: { encuestas: number; promotores: number; detractores: number; nps: number | null; satisfechas: number; csat: number | null };
  engagement: { dau: number; mau: number; stickiness: number | null; acciones: number; usuarios_activos: number; frecuencia_uso: number | null };
  adoption: { cuentas_nuevas: number; tasa_adopcion: number | null; visitantes: number; tasa_conversion: number | null };
  retention: { usuarios_iniciales: number; usuarios_finales: number; usuarios_nuevos: number; usuarios_perdidos: number; crr: number | null; churn: number | null };
  task_success: { intentos: number; exitos: number; errores: number; tsr: number | null; tasa_error: number | null };
}
