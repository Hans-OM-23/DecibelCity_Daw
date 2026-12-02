using System.Data.Common;
using DecibelCity.Api.Models.Domain;
using DecibelCity.Api.Models.Dtos;
using Npgsql;

namespace DecibelCity.Api.Repositories;

/// <summary>
/// Cuentas y catálogo territorial (equivalente a <c>repositories/user_repository.py</c> del backend Python retirado).
/// Recibe siempre el hash ya calculado: nunca ve ni guarda la contraseña.
/// </summary>
/// <param name="dataSource">Origen de conexiones.</param>
public sealed class PostgresUserRepository(NpgsqlDataSource dataSource) : IUserRepository
{
    private const string ProfileSelect = """
        SELECT u.id_usuario, u.nombre_usuario, u.nombres, u.apellidos, u.telefono, u.direccion,
               d.id_distrito, d.nombre_distrito, p.id_provincia, p.nombre_provincia,
               a.id_departamento, a.nombre_departamento, r.nombre_rol, u.fecha_registro,
               u.activo, r.activo
        FROM usuarios u
        JOIN roles_usuario r USING (id_rol)
        JOIN distritos d USING (id_distrito)
        JOIN provincias p ON p.id_provincia = d.id_provincia
        JOIN departamentos a ON a.id_departamento = p.id_departamento
        WHERE u.id_usuario = @id
        """;

    /// <inheritdoc />
    public async Task<TerritoryCatalog> ListTerritoriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Lecturas coherentes entre sí dentro de una sola instantánea.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);

        // Funciones de PostgreSQL (v6): solo elementos activos con toda su jerarquía activa.
        var departamentos = await ReadAllAsync(connection, transaction, "SELECT * FROM fn_listar_departamentos()", r => new Departamento(r.GetInt32(0), r.GetString(1), r.GetString(2)), cancellationToken).ConfigureAwait(false);

        var provincias = await ReadAllAsync(connection, transaction, "SELECT * FROM fn_listar_provincias()", r => new Provincia(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3)), cancellationToken).ConfigureAwait(false);

        var distritos = await ReadAllAsync(connection, transaction, "SELECT * FROM fn_listar_distritos()", r => new Distrito(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3)), cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new TerritoryCatalog(departamentos, provincias, distritos);
    }

    /// <inheritdoc />
    public async Task<CreateUserResult> CreateUserAsync(
        UserRegistration registration, string passwordHash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // fn_registrar_usuario valida la jerarquía territorial activa (FOR SHARE), el rol base activo y la unicidad
        // del nombre de usuario; el perfil se lee en la misma transacción.
        string estado;
        int? userId;
        await using (var command = new NpgsqlCommand("""
            SELECT estado, id_usuario_creado FROM fn_registrar_usuario(
                @departamento, @provincia, @distrito, @nombres, @apellidos, @telefono, @direccion, @usuario, @hash, @rol)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("departamento", registration.IdDepartamento);
            command.Parameters.AddWithValue("provincia", registration.IdProvincia);
            command.Parameters.AddWithValue("distrito", registration.IdDistrito);
            command.Parameters.AddWithValue("nombres", registration.Nombres);
            command.Parameters.AddWithValue("apellidos", registration.Apellidos);
            command.Parameters.AddWithValue("telefono", registration.Telefono);
            command.Parameters.AddWithValue("direccion", registration.Direccion);
            command.Parameters.AddWithValue("usuario", registration.NombreUsuario);
            command.Parameters.AddWithValue("hash", passwordHash);
            command.Parameters.AddWithValue("rol", JuninCatalog.DefaultRole);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            estado = reader.GetString(0);
            userId = reader.IsDBNull(1) ? null : reader.GetInt32(1);
        }

        var status = estado switch
        {
            "created" => CreateUserStatus.Created,
            "district_unavailable" => CreateUserStatus.DistrictUnavailable,
            "username_taken" => CreateUserStatus.UsernameTaken,
            "role_unavailable" => CreateUserStatus.DefaultRoleUnavailable,
            _ => throw new InvalidOperationException("Estado de registro no reconocido."),
        };
        if (status != CreateUserStatus.Created)
        {
            return CreateUserResult.Failed(status);
        }

        var profile = await ReadProfileAsync(connection, transaction, userId!.Value, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new CreateUserResult(CreateUserStatus.Created, profile!.Profile);
    }

    /// <inheritdoc />
    public async Task<StoredCredentials?> FindCredentialsAsync(string nombreUsuario, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id_usuario, password_hash, activo FROM usuarios WHERE lower(nombre_usuario) = lower(@usuario)");
        command.Parameters.AddWithValue("usuario", nombreUsuario);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new StoredCredentials(reader.GetInt32(0), reader.GetString(1), reader.GetBoolean(2))
            : null;
    }

    /// <inheritdoc />
    public async Task UpdatePasswordHashAsync(int idUsuario, string passwordHash, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("UPDATE usuarios SET password_hash = @hash WHERE id_usuario = @id");
        command.Parameters.AddWithValue("hash", passwordHash);
        command.Parameters.AddWithValue("id", idUsuario);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProfileWithStatus?> GetProfileAsync(int idUsuario, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadProfileAsync(connection, null, idUsuario, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ProfileWithStatus?> ReadProfileAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, int idUsuario, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(ProfileSelect, connection, transaction);
        command.Parameters.AddWithValue("id", idUsuario);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var profile = new UserProfile(
            IdUsuario: reader.GetInt32(0),
            NombreUsuario: reader.GetString(1),
            Nombres: reader.GetString(2),
            Apellidos: reader.GetString(3),
            Telefono: reader.GetString(4),
            Direccion: reader.GetString(5),
            IdDistrito: reader.GetInt32(6),
            NombreDistrito: reader.GetString(7),
            IdProvincia: reader.GetInt32(8),
            NombreProvincia: reader.GetString(9),
            IdDepartamento: reader.GetInt32(10),
            NombreDepartamento: reader.GetString(11),
            Rol: reader.GetString(12),
            FechaRegistro: reader.GetFieldValue<DateTimeOffset>(13));
        return new ProfileWithStatus(profile, reader.GetBoolean(14), reader.GetBoolean(15));
    }

    private static async Task<List<T>> ReadAllAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, Func<DbDataReader, T> map, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(map(reader));
        }

        return rows;
    }
}
