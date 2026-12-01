using DecibelCity.Api.Filters;
using DecibelCity.Api.Infrastructure;
using DecibelCity.Api.Models.Dtos;
using DecibelCity.Api.Services;
using DecibelCity.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace DecibelCity.Api.Endpoints;

/// <summary>Métricas de experiencia de usuario HEART: encuesta anónima y agregados públicos.</summary>
public static class HeartEndpoints
{
    /// <summary>Días por defecto del periodo de métricas.</summary>
    public const int DefaultDays = 30;

    /// <summary>Registra <c>POST /api/feedback</c> y <c>GET /api/metrics/heart</c>.</summary>
    /// <param name="routes">Constructor de rutas.</param>
    /// <returns>El mismo constructor.</returns>
    public static IEndpointRouteBuilder MapHeartEndpoints(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api").WithTags("DecibelCity");

        // Exige sesión para limitar el abuso, pero la encuesta no guarda la cuenta, el reporte ni la IP.
        api.MapPost("/feedback", SubmitFeedbackAsync)
            .AddEndpointFilter<OriginValidationFilter>()
            .AddEndpointFilter<ActiveUserFilter>()
            .RequireRateLimiting(RateLimitPolicies.Feedback)
            .Accepts<SatisfactionSurvey>("application/json")
            .WithName("SubmitFeedback")
            .WithSummary("Encuesta de satisfacción anónima (HEART: Happiness)")
            .WithDescription("Campos: recomendacion (0–10, NPS), puntuacion (1–5, CSAT), facilidad (1–5), volveria (opcional) y comentario (opcional, máximo 300). No se relaciona con la cuenta ni con el reporte.")
            .Produces<ErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ValidationErrorResponse>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        // Visita anónima (una por sesión del navegador): solo se guarda el tipo de evento y la fecha.
        api.MapPost("/visits", RegisterVisitAsync)
            .AddEndpointFilter<OriginValidationFilter>()
            .RequireRateLimiting(RateLimitPolicies.Visits)
            .WithName("RegisterVisit")
            .WithSummary("Registra una visita anónima (HEART: Adoption, tasa de conversión)")
            .WithDescription("Sin cuerpo. No guarda IP, cookies ni datos del navegador; responde 204.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ErrorResponse>(StatusCodes.Status429TooManyRequests);

        api.MapGet("/metrics/heart", GetMetricsAsync)
            .WithName("HeartMetrics")
            .WithSummary("Diez métricas HEART: NPS, CSAT, Stickiness, frecuencia de uso, adopción, conversión, retención, cancelación, éxito y error")
            .WithDescription("Parámetro opcional dias de 7 a 365 (30 por defecto). Solo devuelve totales y promedios, sin datos personales.")
            .Produces<ValidationErrorResponse>(StatusCodes.Status422UnprocessableEntity);

        return routes;
    }

    private static async Task<Created> SubmitFeedbackAsync(HttpContext http, IHeartService heart, CancellationToken cancellationToken)
    {
        var survey = RequestValidators.Survey(await JsonBody.ReadAsync(http.Request, cancellationToken).ConfigureAwait(false));
        await heart.SubmitSurveyAsync(survey, cancellationToken).ConfigureAwait(false);
        return TypedResults.Created();
    }

    private static async Task<NoContent> RegisterVisitAsync(IHeartService heart)
    {
        await heart.TrackEventAsync(UsageEvents.Visit).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<HeartMetrics>> GetMetricsAsync(HttpContext http, IHeartService heart, CancellationToken cancellationToken)
    {
        var dias = QueryValidation.OptionalInt(http.Request, "dias", 7, 365, DefaultDays);
        var metrics = await heart.GetMetricsAsync(dias, cancellationToken).ConfigureAwait(false);
        http.Response.Headers.CacheControl = "public, max-age=60";
        return TypedResults.Ok(metrics);
    }
}
