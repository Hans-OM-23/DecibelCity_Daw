-- PostgreSQL 18. Actualización v6 -> v7: corrige la retención en fn_metricas_heart.
-- Las cuentas creadas antes de v6 no tienen ultimo_acceso; con UP = UI - (UF - UN) contaban como pérdidas aunque no
-- hubiera cuentas iniciales. Ahora UF - UN se mide directamente como cuentas iniciales con acceso en el periodo.
-- Solo reemplaza la función (misma firma); no modifica tablas ni datos.

-- ---------------------------------------------------------------- Métricas HEART
-- Diez métricas del framework HEART con sus variables de entrada (fórmulas de la guía del curso).
-- Periodo: últimos p_dias días. DAU y MAU usan siempre 1 y 30 días. Los porcentajes son nulos si el divisor es cero.
--   Happiness:    NPS = %P - %D (promotores 9-10, detractores 0-6);  CSAT = RS / TR x 100 (RS: puntuación 4-5)
--   Engagement:   Stickiness = DAU / MAU x 100;  FU = TA / UA (TA: reportes guardados; UA: cuentas con acceso)
--   Adoption:     TAD = NUF / UA x 100 (NUF: cuentas nuevas);  TC = RC / TV x 100 (RC: registros; TV: visitas)
--   Retention:    CRR = (UF - UN) / UI x 100;  Churn = UP / UI x 100 (UP = UI - (UF - UN))
--                 UF - UN se calcula como las cuentas iniciales (UI) con acceso en el periodo, para que las cuentas
--                 nuevas sin ultimo_acceso (creadas antes de v6) no produzcan valores negativos ni pérdidas ficticias.
--   Task success: TSR = TEX / TI x 100;  TE = ER / TI x 100 (envíos de reportes guardados y rechazados)
-- DAU, MAU, UA y UF se basan en usuarios.ultimo_acceso (inicio de sesión o registro).
CREATE OR REPLACE FUNCTION fn_metricas_heart(p_dias INTEGER)
RETURNS TABLE (
    dias INTEGER,
    encuestas BIGINT, promotores BIGINT, detractores BIGINT, nps NUMERIC, satisfechas BIGINT, csat NUMERIC,
    dau BIGINT, mau BIGINT, stickiness NUMERIC, acciones BIGINT, usuarios_activos BIGINT, frecuencia_uso NUMERIC,
    cuentas_nuevas BIGINT, tasa_adopcion NUMERIC, visitantes BIGINT, tasa_conversion NUMERIC,
    usuarios_iniciales BIGINT, usuarios_finales BIGINT, usuarios_perdidos BIGINT, crr NUMERIC, churn NUMERIC,
    intentos BIGINT, exitos BIGINT, errores BIGINT, tsr NUMERIC, tasa_error NUMERIC)
LANGUAGE sql STABLE AS $$
    WITH limite AS (SELECT CURRENT_TIMESTAMP - make_interval(days => p_dias) AS desde),
    enc AS (
        SELECT COUNT(*) AS tr,
               COUNT(*) FILTER (WHERE e.recomendacion >= 9) AS p,
               COUNT(*) FILTER (WHERE e.recomendacion <= 6) AS d,
               COUNT(*) FILTER (WHERE e.puntuacion >= 4) AS rs
        FROM encuestas_satisfaccion e, limite l WHERE e.fecha_hora >= l.desde),
    cta AS (
        SELECT COUNT(*) FILTER (WHERE u.ultimo_acceso >= CURRENT_TIMESTAMP - INTERVAL '1 day') AS dau,
               COUNT(*) FILTER (WHERE u.ultimo_acceso >= CURRENT_TIMESTAMP - INTERVAL '30 days') AS mau,
               COUNT(*) FILTER (WHERE u.ultimo_acceso >= l.desde) AS ua,
               COUNT(*) FILTER (WHERE u.fecha_registro >= l.desde) AS un,
               COUNT(*) FILTER (WHERE u.fecha_registro < l.desde) AS ui,
               COUNT(*) FILTER (WHERE u.fecha_registro < l.desde AND u.ultimo_acceso >= l.desde) AS retenidos
        FROM usuarios u, limite l),
    rep AS (SELECT COUNT(*) AS ta FROM reportes_ciudadanos r, limite l WHERE r.fecha_hora >= l.desde),
    evt AS (
        SELECT COUNT(*) FILTER (WHERE v.tipo_evento = 'visita') AS tv,
               COUNT(*) FILTER (WHERE v.tipo_evento = 'reporte_intentado') AS ti,
               COUNT(*) FILTER (WHERE v.tipo_evento = 'reporte_enviado') AS tex,
               COUNT(*) FILTER (WHERE v.tipo_evento = 'reporte_fallido') AS er
        FROM eventos_uso v, limite l WHERE v.fecha_hora >= l.desde),
    ret AS (SELECT cta.*, cta.ui - cta.retenidos AS up FROM cta)
    SELECT p_dias,
           enc.tr, enc.p, enc.d,
           CASE WHEN enc.tr > 0 THEN round(100.0 * enc.p / enc.tr - 100.0 * enc.d / enc.tr, 1) END,
           enc.rs,
           CASE WHEN enc.tr > 0 THEN round(100.0 * enc.rs / enc.tr, 1) END,
           ret.dau, ret.mau,
           CASE WHEN ret.mau > 0 THEN round(100.0 * ret.dau / ret.mau, 1) END,
           rep.ta, ret.ua,
           CASE WHEN ret.ua > 0 THEN round(1.0 * rep.ta / ret.ua, 2) END,
           ret.un,
           CASE WHEN ret.ua > 0 THEN round(100.0 * ret.un / ret.ua, 1) END,
           evt.tv,
           CASE WHEN evt.tv > 0 THEN round(100.0 * ret.un / evt.tv, 1) END,
           ret.ui, ret.ua, ret.up,
           CASE WHEN ret.ui > 0 THEN round(100.0 * ret.retenidos / ret.ui, 1) END,
           CASE WHEN ret.ui > 0 THEN round(100.0 * ret.up / ret.ui, 1) END,
           evt.ti, evt.tex, evt.er,
           CASE WHEN evt.ti > 0 THEN round(100.0 * evt.tex / evt.ti, 1) END,
           CASE WHEN evt.ti > 0 THEN round(100.0 * evt.er / evt.ti, 1) END
    FROM enc, ret, rep, evt
$$;

UPDATE decibelcity_schema SET version = 7, applied_at = CURRENT_TIMESTAMP;
