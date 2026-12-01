namespace DecibelCity.Api.Models.Dtos;

/// <summary>Encuesta de satisfacción anónima (Happiness): no se relaciona con la cuenta ni con el reporte.</summary>
public sealed class SatisfactionSurvey
{
    /// <summary>Probabilidad de recomendar la plataforma de 0 a 10 (NPS).</summary>
    public required int Recomendacion { get; init; }

    /// <summary>Satisfacción general de 1 a 5 (CSAT: 4 y 5 cuentan como satisfechas).</summary>
    public required int Puntuacion { get; init; }

    /// <summary>Facilidad de uso de 1 a 5.</summary>
    public required int Facilidad { get; init; }

    /// <summary>Si volvería a usar la plataforma (opcional).</summary>
    public bool? Volveria { get; init; }

    /// <summary>Comentario opcional de hasta 300 caracteres.</summary>
    public string? Comentario { get; init; }
}

/// <summary>Tipos de evento de uso registrados por el servidor.</summary>
public static class UsageEvents
{
    /// <summary>Visita: una por sesión del navegador (variable TV de la tasa de conversión).</summary>
    public const string Visit = "visita";

    /// <summary>Envío autorizado que comienza a procesarse (TI).</summary>
    public const string ReportAttempted = "reporte_intentado";

    /// <summary>Reporte guardado (TEX).</summary>
    public const string ReportSent = "reporte_enviado";

    /// <summary>Envío rechazado por validación del lugar o por indisponibilidad de Nominatim (ER).</summary>
    public const string ReportFailed = "reporte_fallido";
}

/// <summary>Diez métricas del framework HEART con sus variables de entrada (sin datos personales).</summary>
/// <param name="Dias">Días del periodo.</param>
/// <param name="Happiness">NPS y CSAT.</param>
/// <param name="Engagement">Stickiness y frecuencia de uso.</param>
/// <param name="Adoption">Tasa de adopción y de conversión.</param>
/// <param name="Retention">Tasa de retención y de cancelación.</param>
/// <param name="TaskSuccess">Tasa de éxito y de error.</param>
public sealed record HeartMetrics(
    int Dias,
    HappinessMetrics Happiness,
    EngagementMetrics Engagement,
    AdoptionMetrics Adoption,
    RetentionMetrics Retention,
    TaskSuccessMetrics TaskSuccess);

/// <summary>Happiness: NPS = %P − %D y CSAT = RS / TR × 100.</summary>
/// <param name="Encuestas">TR: total de respuestas.</param>
/// <param name="Promotores">Respuestas de 9 o 10.</param>
/// <param name="Detractores">Respuestas de 0 a 6.</param>
/// <param name="Nps">Net Promoter Score (−100 a 100) o <c>null</c> sin respuestas.</param>
/// <param name="Satisfechas">RS: puntuaciones de 4 o 5.</param>
/// <param name="Csat">Customer Satisfaction (%) o <c>null</c> sin respuestas.</param>
public sealed record HappinessMetrics(long Encuestas, long Promotores, long Detractores, decimal? Nps, long Satisfechas, decimal? Csat);

/// <summary>Engagement: Stickiness = DAU / MAU × 100 y FU = TA / UA.</summary>
/// <param name="Dau">Cuentas con acceso en el último día.</param>
/// <param name="Mau">Cuentas con acceso en los últimos 30 días.</param>
/// <param name="Stickiness">Stickiness (%) o <c>null</c> si MAU es cero.</param>
/// <param name="Acciones">TA: reportes guardados en el periodo.</param>
/// <param name="UsuariosActivos">UA: cuentas con acceso en el periodo.</param>
/// <param name="FrecuenciaUso">Reportes por usuario activo o <c>null</c> si UA es cero.</param>
public sealed record EngagementMetrics(long Dau, long Mau, decimal? Stickiness, long Acciones, long UsuariosActivos, decimal? FrecuenciaUso);

/// <summary>Adoption: TAD = NUF / UA × 100 y TC = RC / TV × 100.</summary>
/// <param name="CuentasNuevas">NUF y RC: cuentas registradas en el periodo.</param>
/// <param name="TasaAdopcion">Tasa de adopción (%) o <c>null</c> si UA es cero.</param>
/// <param name="Visitantes">TV: visitas (una por sesión del navegador).</param>
/// <param name="TasaConversion">Tasa de conversión a registro (%) o <c>null</c> sin visitas.</param>
public sealed record AdoptionMetrics(long CuentasNuevas, decimal? TasaAdopcion, long Visitantes, decimal? TasaConversion);

/// <summary>Retention: CRR = (UF − UN) / UI × 100 y Churn = UP / UI × 100.</summary>
/// <param name="UsuariosIniciales">UI: cuentas existentes al inicio del periodo.</param>
/// <param name="UsuariosFinales">UF: cuentas con acceso en el periodo.</param>
/// <param name="UsuariosNuevos">UN: cuentas registradas en el periodo.</param>
/// <param name="UsuariosPerdidos">UP: cuentas iniciales sin acceso en el periodo.</param>
/// <param name="Crr">Tasa de retención (%) o <c>null</c> si UI es cero.</param>
/// <param name="Churn">Tasa de cancelación (%) o <c>null</c> si UI es cero.</param>
public sealed record RetentionMetrics(long UsuariosIniciales, long UsuariosFinales, long UsuariosNuevos, long UsuariosPerdidos, decimal? Crr, decimal? Churn);

/// <summary>Task success: TSR = TEX / TI × 100 y TE = ER / TI × 100.</summary>
/// <param name="Intentos">TI: envíos de reportes autorizados.</param>
/// <param name="Exitos">TEX: reportes guardados.</param>
/// <param name="Errores">ER: envíos rechazados.</param>
/// <param name="Tsr">Tasa de éxito (%) o <c>null</c> sin intentos.</param>
/// <param name="TasaError">Tasa de error (%) o <c>null</c> sin intentos.</param>
public sealed record TaskSuccessMetrics(long Intentos, long Exitos, long Errores, decimal? Tsr, decimal? TasaError);
