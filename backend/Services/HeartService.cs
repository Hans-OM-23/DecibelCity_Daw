using DecibelCity.Api.Models.Dtos;
using DecibelCity.Api.Repositories;

namespace DecibelCity.Api.Services;

/// <summary>Métricas HEART: eventos y accesos que nunca alteran la respuesta principal, encuesta y agregados.</summary>
public interface IHeartService
{
    /// <summary>Registra un evento de uso; un fallo se registra en el log y no se propaga.</summary>
    /// <param name="tipo">Tipo (<see cref="UsageEvents"/>).</param>
    /// <returns>Tarea asíncrona.</returns>
    Task TrackEventAsync(string tipo);

    /// <summary>Registra un acceso de la cuenta; un fallo se registra en el log y no se propaga.</summary>
    /// <param name="idUsuario">Cuenta.</param>
    /// <returns>Tarea asíncrona.</returns>
    Task TrackAccessAsync(int idUsuario);

    /// <summary>Guarda una encuesta anónima.</summary>
    /// <param name="survey">Encuesta validada.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns>Tarea asíncrona.</returns>
    Task SubmitSurveyAsync(SatisfactionSurvey survey, CancellationToken cancellationToken = default);

    /// <summary>Métricas agregadas de los últimos días.</summary>
    /// <param name="dias">Días (de 7 a 365).</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns>Métricas.</returns>
    Task<HeartMetrics> GetMetricsAsync(int dias, CancellationToken cancellationToken = default);
}

/// <summary>Implementación sobre <see cref="IHeartRepository"/>.</summary>
/// <param name="repository">Persistencia.</param>
/// <param name="logger">Registro.</param>
public sealed partial class HeartService(IHeartRepository repository, ILogger<HeartService> logger) : IHeartService
{
    /// <inheritdoc />
    public async Task TrackEventAsync(string tipo)
    {
        try
        {
            // Sin token de la petición: el evento se registra aunque el cliente se desconecte.
            await repository.RecordEventAsync(tipo, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // La telemetría nunca debe romper el flujo principal.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogTrackingFailed(logger, "evento", exception.GetType().Name);
        }
    }

    /// <inheritdoc />
    public async Task TrackAccessAsync(int idUsuario)
    {
        try
        {
            await repository.RecordAccessAsync(idUsuario, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // La telemetría nunca debe romper el inicio de sesión.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogTrackingFailed(logger, "acceso", exception.GetType().Name);
        }
    }

    /// <inheritdoc />
    public Task SubmitSurveyAsync(SatisfactionSurvey survey, CancellationToken cancellationToken = default) =>
        repository.SaveSurveyAsync(survey, cancellationToken);

    /// <inheritdoc />
    public Task<HeartMetrics> GetMetricsAsync(int dias, CancellationToken cancellationToken = default) =>
        repository.GetMetricsAsync(dias, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo registrar la métrica HEART ({Kind}: {Reason}).")]
    private static partial void LogTrackingFailed(ILogger logger, string kind, string reason);
}
