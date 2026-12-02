using DecibelCity.Api.Models.Dtos;
using Npgsql;
using NpgsqlTypes;

namespace DecibelCity.Api.Repositories;

/// <summary>Persistencia PostgreSQL de puntos, fuentes y reportes (una conexión por operación).</summary>
/// <param name="dataSource">Origen de conexiones.</param>
public sealed class PostgresNoiseRepository(NpgsqlDataSource dataSource) : INoiseRepository
{
    // Las consultas y la escritura se delegan en funciones de PostgreSQL (esquema v6, upgrade_v6.sql).
    private const string HotspotSelect = "SELECT * FROM fn_listar_puntos_criticos()";

    /// <inheritdoc />
    public async Task<IReadOnlyList<Hotspot>> ListHotspotsAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(HotspotSelect);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var hotspots = new List<Hotspot>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            hotspots.Add(new Hotspot(
                Id: reader.GetString(0),
                Name: reader.GetString(1),
                Area: reader.GetString(2),
                District: reader.GetString(3),
                Sector: reader.GetString(4),
                Decibels: reader.GetDouble(5),
                Source: reader.GetString(6),
                SourceLabel: reader.GetString(7),
                Description: reader.GetString(8),
                TimeLabel: reader.GetString(9),
                X: reader.GetDouble(10),
                Y: reader.GetDouble(11),
                ReferenceLimit: reader.GetDouble(12),
                Illustrative: reader.GetBoolean(13),
                Latitude: reader.IsDBNull(14) ? null : reader.GetDouble(14),
                Longitude: reader.IsDBNull(15) ? null : reader.GetDouble(15)));
        }

        return hotspots;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<NoiseSourceOption>> ListSourcesAsync(CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT * FROM fn_listar_fuentes()");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var sources = new List<NoiseSourceOption>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sources.Add(new NoiseSourceOption(reader.GetString(0), reader.GetString(1)));
        }

        return sources;
    }

    /// <inheritdoc />
    public async Task SaveReportAsync(NoiseReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);

        // fn_registrar_reporte guarda o actualiza el lugar verificado (tabla lugares) y el reporte, sin columnas de
        // cuenta: no se relaciona con la persona que lo envió. El mapa lo muestra mediante fn_listar_puntos_criticos.
        await using var command = dataSource.CreateCommand("""
            SELECT fn_registrar_reporte(@id, @fuente, @descripcion, @nivel, @fecha, @estado, @lugar,
                                        @direccion, @latitud, @longitud)
            """);
        command.Parameters.AddWithValue("id", report.Id);
        command.Parameters.AddWithValue("fuente", report.Source);
        command.Parameters.AddWithValue("descripcion", report.Description);
        command.Parameters.Add(new NpgsqlParameter("nivel", NpgsqlDbType.Double) { Value = (object?)report.Decibels ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("fecha", NpgsqlDbType.TimestampTz) { Value = report.CreatedAt.ToUniversalTime() });
        command.Parameters.AddWithValue("estado", report.Status);
        command.Parameters.AddWithValue("lugar", report.PlaceId);
        command.Parameters.AddWithValue("direccion", report.Location);
        command.Parameters.Add(new NpgsqlParameter("latitud", NpgsqlDbType.Double) { Value = report.Latitude });
        command.Parameters.Add(new NpgsqlParameter("longitud", NpgsqlDbType.Double) { Value = report.Longitude });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
