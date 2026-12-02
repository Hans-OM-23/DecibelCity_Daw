using DecibelCity.Api.Models.Dtos;
using Npgsql;
using NpgsqlTypes;

namespace DecibelCity.Api.Repositories;

/// <summary>Métricas HEART mediante las funciones <c>fn_registrar_*</c> y <c>fn_metricas_heart</c> (esquema v6).</summary>
/// <param name="dataSource">Origen de conexiones.</param>
public sealed class PostgresHeartRepository(NpgsqlDataSource dataSource) : IHeartRepository
{
    /// <inheritdoc />
    public async Task RecordEventAsync(string tipo, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT fn_registrar_evento(@tipo)");
        command.Parameters.AddWithValue("tipo", tipo);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RecordAccessAsync(int idUsuario, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT fn_registrar_acceso(@id)");
        command.Parameters.AddWithValue("id", idUsuario);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveSurveyAsync(SatisfactionSurvey survey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(survey);
        await using var command = dataSource.CreateCommand("SELECT fn_registrar_encuesta(@recomendacion, @puntuacion, @facilidad, @volveria, @comentario)");
        command.Parameters.AddWithValue("recomendacion", survey.Recomendacion);
        command.Parameters.AddWithValue("puntuacion", survey.Puntuacion);
        command.Parameters.AddWithValue("facilidad", survey.Facilidad);
        command.Parameters.Add(new NpgsqlParameter("volveria", NpgsqlDbType.Boolean) { Value = (object?)survey.Volveria ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("comentario", NpgsqlDbType.Text) { Value = (object?)survey.Comentario ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<HeartMetrics> GetMetricsAsync(int dias, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM fn_metricas_heart(@dias)");
        command.Parameters.AddWithValue("dias", dias);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        decimal? Dec(string name) => reader.IsDBNull(reader.GetOrdinal(name)) ? null : reader.GetDecimal(reader.GetOrdinal(name));
        long Long(string name) => reader.GetInt64(reader.GetOrdinal(name));
        return new HeartMetrics(
            reader.GetInt32(reader.GetOrdinal("dias")),
            new HappinessMetrics(Long("encuestas"), Long("promotores"), Long("detractores"), Dec("nps"), Long("satisfechas"), Dec("csat")),
            new EngagementMetrics(Long("dau"), Long("mau"), Dec("stickiness"), Long("acciones"), Long("usuarios_activos"), Dec("frecuencia_uso")),
            new AdoptionMetrics(Long("cuentas_nuevas"), Dec("tasa_adopcion"), Long("visitantes"), Dec("tasa_conversion")),
            new RetentionMetrics(Long("usuarios_iniciales"), Long("usuarios_finales"), Long("cuentas_nuevas"), Long("usuarios_perdidos"), Dec("crr"), Dec("churn")),
            new TaskSuccessMetrics(Long("intentos"), Long("exitos"), Long("errores"), Dec("tsr"), Dec("tasa_error")));
    }
}
