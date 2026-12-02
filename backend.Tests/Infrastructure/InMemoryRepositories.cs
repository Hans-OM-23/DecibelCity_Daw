using System.Collections.Concurrent;
using DecibelCity.Api.Models.Domain;
using DecibelCity.Api.Models.Dtos;
using DecibelCity.Api.Repositories;
using DecibelCity.Api.Services;

namespace DecibelCity.Api.Tests.Infrastructure;

/// <summary>Repositorio de cuentas en memoria con las mismas reglas de jerarquía, rol y unicidad que PostgreSQL.</summary>
public sealed class InMemoryUserRepository : IUserRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, StoredUser> _users = [];
    private int _nextId = 1;

    /// <summary>Departamentos (id, ubigeo, nombre, activo).</summary>
    public List<(Departamento Item, bool Activo)> Departamentos { get; } = [(new Departamento(1, "12", "Junín"), true)];

    /// <summary>Provincias.</summary>
    public List<(Provincia Item, bool Activo)> Provincias { get; } =
    [
        (new Provincia(1, 1, "1201", "Huancayo"), true),
        (new Provincia(9, 1, "1209", "Chupaca"), true),
    ];

    /// <summary>Distritos.</summary>
    public List<(Distrito Item, bool Activo)> Distritos { get; } =
    [
        (new Distrito(1, 1, "120101", "Huancayo"), true),
        (new Distrito(5, 1, "120107", "Chilca"), true),
        (new Distrito(116, 9, "120901", "Chupaca"), true),
    ];

    /// <summary>Estado del rol base.</summary>
    public bool RoleActive { get; set; } = true;

    /// <summary>Número de cuentas.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _users.Count;
            }
        }
    }

    /// <summary>Hash almacenado de una cuenta.</summary>
    /// <param name="nombreUsuario">Usuario.</param>
    /// <returns>Hash.</returns>
    public string HashOf(string nombreUsuario)
    {
        lock (_gate)
        {
            return _users.Values.Single(u => u.Profile.NombreUsuario == nombreUsuario).PasswordHash;
        }
    }

    /// <summary>Inserta una cuenta directamente (p. ej., con un hash de argon2-cffi).</summary>
    /// <param name="nombreUsuario">Usuario.</param>
    /// <param name="passwordHash">Hash.</param>
    /// <returns>Identificador.</returns>
    public int Seed(string nombreUsuario, string passwordHash)
    {
        lock (_gate)
        {
            var id = _nextId++;
            _users[id] = new StoredUser(Profile(id, nombreUsuario, 1), passwordHash, true);
            return id;
        }
    }

    /// <summary>Activa o desactiva todas las cuentas.</summary>
    /// <param name="active">Estado.</param>
    public void SetAllUsersActive(bool active)
    {
        lock (_gate)
        {
            foreach (var key in _users.Keys.ToList())
            {
                _users[key] = _users[key] with { Activo = active };
            }
        }
    }

    /// <summary>Elimina todas las cuentas.</summary>
    public void DeleteAll()
    {
        lock (_gate)
        {
            _users.Clear();
        }
    }

    /// <inheritdoc />
    public Task<TerritoryCatalog> ListTerritoriesAsync(CancellationToken cancellationToken = default)
    {
        var deps = Departamentos.Where(d => d.Activo).Select(d => d.Item).ToList();
        var provs = Provincias.Where(p => p.Activo && deps.Any(d => d.IdDepartamento == p.Item.IdDepartamento)).Select(p => p.Item).ToList();
        var dists = Distritos.Where(d => d.Activo && provs.Any(p => p.IdProvincia == d.Item.IdProvincia)).Select(d => d.Item).ToList();
        return Task.FromResult(new TerritoryCatalog(deps, provs, dists));
    }

    /// <inheritdoc />
    public Task<CreateUserResult> CreateUserAsync(UserRegistration registration, string passwordHash, CancellationToken cancellationToken = default)
    {
        var district = Distritos.FirstOrDefault(d => d.Item.IdDistrito == registration.IdDistrito);
        var province = Provincias.FirstOrDefault(p => p.Item.IdProvincia == registration.IdProvincia);
        var department = Departamentos.FirstOrDefault(d => d.Item.IdDepartamento == registration.IdDepartamento);
        if (district.Item is null || province.Item is null || department.Item is null
            || district.Item.IdProvincia != province.Item.IdProvincia || province.Item.IdDepartamento != department.Item.IdDepartamento
            || !district.Activo || !province.Activo || !department.Activo)
        {
            return Task.FromResult(CreateUserResult.Failed(CreateUserStatus.DistrictUnavailable));
        }

        if (!RoleActive)
        {
            return Task.FromResult(CreateUserResult.Failed(CreateUserStatus.DefaultRoleUnavailable));
        }

        lock (_gate)
        {
            if (_users.Values.Any(u => string.Equals(u.Profile.NombreUsuario, registration.NombreUsuario, StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(CreateUserResult.Failed(CreateUserStatus.UsernameTaken));
            }

            var id = _nextId++;
            var profile = Profile(id, registration.NombreUsuario, registration.IdDistrito) with
            {
                Nombres = registration.Nombres,
                Apellidos = registration.Apellidos,
                Telefono = registration.Telefono,
                Direccion = registration.Direccion,
            };
            _users[id] = new StoredUser(profile, passwordHash, true);
            return Task.FromResult(new CreateUserResult(CreateUserStatus.Created, profile));
        }
    }

    /// <inheritdoc />
    public Task<StoredCredentials?> FindCredentialsAsync(string nombreUsuario, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var user = _users.Values.FirstOrDefault(u => string.Equals(u.Profile.NombreUsuario, nombreUsuario, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(user is null ? null : new StoredCredentials(user.Profile.IdUsuario, user.PasswordHash, user.Activo));
        }
    }

    /// <inheritdoc />
    public Task UpdatePasswordHashAsync(int idUsuario, string passwordHash, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _users[idUsuario] = _users[idUsuario] with { PasswordHash = passwordHash };
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ProfileWithStatus?> GetProfileAsync(int idUsuario, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_users.TryGetValue(idUsuario, out var user)
                ? new ProfileWithStatus(user.Profile, user.Activo, RoleActive)
                : null);
        }
    }

    private UserProfile Profile(int id, string nombreUsuario, int idDistrito)
    {
        var district = Distritos.First(d => d.Item.IdDistrito == idDistrito).Item;
        var province = Provincias.First(p => p.Item.IdProvincia == district.IdProvincia).Item;
        var department = Departamentos.First(d => d.Item.IdDepartamento == province.IdDepartamento).Item;
        return new UserProfile(id, nombreUsuario, "Ana María", "Quispe Rojas", "+51 964 123 456", "Jr. Ica 123, Huancayo",
            district.IdDistrito, district.NombreDistrito, province.IdProvincia, province.NombreProvincia,
            department.IdDepartamento, department.NombreDepartamento, "ciudadano",
            new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
    }

    private sealed record StoredUser(UserProfile Profile, string PasswordHash, bool Activo);
}

/// <summary>Repositorio de puntos y reportes en memoria.</summary>
public sealed class InMemoryNoiseRepository : INoiseRepository
{
    private readonly List<Hotspot> _hotspots = [.. NoiseCatalog.DemoHotspots];

    /// <summary>Reportes guardados.</summary>
    public ConcurrentQueue<NoiseReport> Reports { get; } = new();

    /// <inheritdoc />
    public Task<IReadOnlyList<Hotspot>> ListHotspotsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Hotspot>>(_hotspots.AsReadOnly());

    /// <inheritdoc />
    public Task<IReadOnlyList<NoiseSourceOption>> ListSourcesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(NoiseCatalog.Sources);

    /// <inheritdoc />
    public Task SaveReportAsync(NoiseReport report, CancellationToken cancellationToken = default)
    {
        Reports.Enqueue(report);
        var sourceLabel = NoiseCatalog.Sources.FirstOrDefault(s => s.Value == report.Source)?.Label ?? report.Source;
        _hotspots.Add(new Hotspot(
            Id: report.Id,
            Name: report.Location,
            Area: "Huancayo",
            District: "Huancayo",
            Sector: "Reporte ciudadano",
            Decibels: report.Decibels ?? 70.0,
            Source: report.Source,
            SourceLabel: sourceLabel,
            Description: report.Description,
            TimeLabel: $"Reportado {report.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}",
            X: 50.0,
            Y: 50.0,
            ReferenceLimit: 70.0,
            Illustrative: false,
            Latitude: report.Latitude,
            Longitude: report.Longitude));
        return Task.CompletedTask;
    }
}

/// <summary>Métricas HEART en memoria.</summary>
public sealed class InMemoryHeartRepository : IHeartRepository
{
    /// <summary>Eventos registrados.</summary>
    public ConcurrentQueue<string> Events { get; } = new();

    /// <summary>Accesos registrados por cuenta.</summary>
    public ConcurrentQueue<int> Accesses { get; } = new();

    /// <summary>Encuestas guardadas.</summary>
    public ConcurrentQueue<SatisfactionSurvey> Surveys { get; } = new();

    /// <summary>Hace fallar el registro de eventos y accesos (la respuesta principal no debe cambiar).</summary>
    public bool FailTracking { get; set; }

    /// <inheritdoc />
    public Task RecordEventAsync(string tipo, CancellationToken cancellationToken = default)
    {
        if (FailTracking)
        {
            throw new InvalidOperationException("Fallo simulado de telemetría.");
        }

        Events.Enqueue(tipo);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RecordAccessAsync(int idUsuario, CancellationToken cancellationToken = default)
    {
        if (FailTracking)
        {
            throw new InvalidOperationException("Fallo simulado de telemetría.");
        }

        Accesses.Enqueue(idUsuario);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SaveSurveyAsync(SatisfactionSurvey survey, CancellationToken cancellationToken = default)
    {
        Surveys.Enqueue(survey);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<HeartMetrics> GetMetricsAsync(int dias, CancellationToken cancellationToken = default)
    {
        var surveys = Surveys.ToArray();
        var events = Events.ToArray();
        long Count(string type) => events.LongCount(e => e == type);
        decimal? Pct(long part, long total) => total == 0 ? null : Math.Round(100m * part / total, 1);
        long tr = surveys.Length;
        long promoters = surveys.LongCount(x => x.Recomendacion >= 9);
        long detractors = surveys.LongCount(x => x.Recomendacion <= 6);
        long satisfied = surveys.LongCount(x => x.Puntuacion >= 4);
        var attempts = Count(UsageEvents.ReportAttempted);
        var sent = Count(UsageEvents.ReportSent);
        var failed = Count(UsageEvents.ReportFailed);
        return Task.FromResult(new HeartMetrics(
            dias,
            new HappinessMetrics(tr, promoters, detractors, tr == 0 ? null : Math.Round(100m * promoters / tr - 100m * detractors / tr, 1), satisfied, Pct(satisfied, tr)),
            new EngagementMetrics(0, 0, null, sent, 0, null),
            new AdoptionMetrics(0, null, Count(UsageEvents.Visit), null),
            new RetentionMetrics(0, 0, 0, 0, null, null),
            new TaskSuccessMetrics(attempts, sent, failed, Pct(sent, attempts), Pct(failed, attempts))));
    }
}

/// <summary>Inicializador vacío para pruebas sin base de datos.</summary>
public sealed class NoopDatabaseInitializer : IDatabaseInitializer
{
    /// <inheritdoc />
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
