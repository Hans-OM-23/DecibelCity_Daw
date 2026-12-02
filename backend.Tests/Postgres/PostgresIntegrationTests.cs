using System.Net;
using DecibelCity.Api.Errors;
using DecibelCity.Api.Repositories;
using DecibelCity.Api.Services.Security;
using DecibelCity.Api.Tests.Infrastructure;

namespace DecibelCity.Api.Tests.Postgres;

/// <summary>
/// Esquema v6 real (funciones y métricas HEART), catálogos INEI, cuentas, sesiones y reportes sobre PostgreSQL.
/// Requiere <c>DECIBELCITY_TEST_DATABASE_URL</c> (base exclusiva terminada en <c>_test</c>).
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class PostgresIntegrationTests
{
    [Fact]
    public async Task Initialize_CreatesSchemaV6WithFourteenTablesAndJuninCatalog()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory();
        using var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health", TestContext.Current.CancellationToken)).StatusCode);
        var tables = (await db.RowsAsync("""
            SELECT table_name FROM information_schema.tables
            WHERE table_schema = current_schema() AND table_type = 'BASE TABLE'
            """)).Select(r => (string)r[0]!).ToHashSet();
        Assert.Equal(new HashSet<string>(PostgresDatabaseInitializer.DomainTables) { "decibelcity_schema" }, tables);
        Assert.Equal(PostgresDatabaseInitializer.SchemaVersion, await db.ScalarAsync<int>("SELECT version FROM decibelcity_schema"));
        Assert.Equal(14, PostgresDatabaseInitializer.DomainTables.Count);
        var functions = (await db.RowsAsync("""
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = current_schema() AND p.proname LIKE 'fn\_%'
            """)).Select(r => (string)r[0]!).ToHashSet();
        Assert.Equal(new HashSet<string>
        {
            "fn_listar_puntos_criticos", "fn_listar_fuentes", "fn_listar_departamentos", "fn_listar_provincias", "fn_listar_distritos",
            "fn_registrar_reporte", "fn_registrar_usuario", "fn_registrar_acceso", "fn_registrar_evento", "fn_registrar_encuesta",
            "fn_metricas_heart",
        }, functions);

        var catalog = await (await client.GetAsync("/api/territories", TestContext.Current.CancellationToken)).JsonAsync();
        Assert.Equal("""[{"id_departamento":1,"ubigeo":"12","nombre_departamento":"Junín"}]""", catalog.GetProperty("departamentos").GetRawText());
        Assert.Equal(9, catalog.GetProperty("provincias").GetArrayLength());
        var districts = catalog.GetProperty("distritos").EnumerateArray().ToList();
        Assert.Equal(124, districts.Count);
        var perProvince = districts.GroupBy(d => d.GetProperty("ubigeo").GetString()![..4]).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int>
        {
            ["1201"] = 28, ["1202"] = 15, ["1203"] = 6, ["1204"] = 34, ["1205"] = 4, ["1206"] = 9, ["1207"] = 9, ["1208"] = 10, ["1209"] = 9,
        }, perProvince);
        var names = districts.ToDictionary(d => d.GetProperty("ubigeo").GetString()!, d => d.GetProperty("nombre_distrito").GetString());
        Assert.Equal("Huancán", names["120119"]);
        Assert.Equal("Santa Bárbara de Carhuacayán", names["120807"]);
        Assert.Equal("San Pedro de Chunán", names["120429"]);
        Assert.Equal(1, await db.ScalarAsync<int>("SELECT id_provincia FROM provincias WHERE ubigeo = '1201'"));

        var links = await db.RowsAsync("""
            SELECT p.id_punto, d.ubigeo FROM puntos_criticos p JOIN distritos d USING (id_distrito) ORDER BY p.id_punto
            """);
        Assert.Equal(["120101", "120101", "120107"], links.Select(r => (string)r[1]!));
        var hotspots = await (await client.GetAsync("/api/hotspots", TestContext.Current.CancellationToken)).JsonAsync();
        Assert.Equal([74d, 78d, 69d], hotspots.EnumerateArray().Select(h => h.GetProperty("decibels").GetDouble()));
        Assert.Equal(5, (await (await client.GetAsync("/api/noise-sources", TestContext.Current.CancellationToken)).JsonAsync()).GetArrayLength());
    }

    [Fact]
    public async Task Initialize_IsIdempotentAndPreservesCustomizations()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var first = db.CreateFactory())
        {
            first.CreateBrowserClient().Dispose();
        }

        await db.ExecuteAsync("UPDATE distritos SET nombre_distrito = 'Chilca (personalizado)', activo = FALSE WHERE ubigeo = '120107'");
        await db.ExecuteAsync("UPDATE roles_usuario SET descripcion = 'Descripción propia' WHERE nombre_rol = 'ciudadano'");

        using (var second = db.CreateFactory())
        {
            second.CreateBrowserClient().Dispose();
        }

        Assert.Equal(124L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM distritos"));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM puntos_criticos"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM roles_usuario"));
        var chilca = (await db.RowsAsync("SELECT nombre_distrito, activo FROM distritos WHERE ubigeo = '120107'")).Single();
        Assert.Equal("Chilca (personalizado)", chilca[0]);
        Assert.Equal(false, chilca[1]);
        Assert.Equal("Descripción propia", await db.ScalarAsync<string>("SELECT descripcion FROM roles_usuario"));
    }

    [Fact]
    public async Task Initialize_UpgradesV4InPlaceWithoutLosingData()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var first = db.CreateFactory())
        {
            first.CreateBrowserClient().Dispose();
        }

        // Estructura v4: idéntica a v5 sin la tabla usuarios (y sin lo añadido en v6).
        await db.ExecuteAsync("DROP TABLE encuestas_satisfaccion, eventos_uso, usuarios, lugares CASCADE; DROP INDEX reportes_ciudadanos_lugar_idx; UPDATE decibelcity_schema SET version = 4");

        using (var upgraded = db.CreateFactory())
        {
            upgraded.CreateBrowserClient().Dispose();
        }

        Assert.Equal(PostgresDatabaseInitializer.SchemaVersion, await db.ScalarAsync<int>("SELECT version FROM decibelcity_schema"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM usuarios"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM eventos_uso"));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM puntos_criticos"));
    }

    [Fact]
    public async Task Initialize_UpgradesV5ToV6WithoutLosingData()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var first = db.CreateFactory())
        using (var client = first.CreateBrowserClient())
        {
            await client.RegisterAsync();
            Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);
        }

        // Estructura v5: sin tablas HEART, sin columnas de acceso y sin funciones.
        var functions = (await db.RowsAsync("""
            SELECT p.oid::regprocedure::text FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = current_schema() AND p.proname LIKE 'fn\_%'
            """)).Select(r => (string)r[0]!);
        var drops = string.Concat(functions.Select(f => $"DROP FUNCTION {f}; "));
        await db.ExecuteAsync(drops + """
            DROP TABLE encuestas_satisfaccion, eventos_uso, lugares CASCADE;
            DROP INDEX reportes_ciudadanos_lugar_idx;
            ALTER TABLE usuarios DROP COLUMN ultimo_acceso, DROP COLUMN total_accesos;
            INSERT INTO puntos_criticos
                (id_punto, id_tipo_fuente, nombre, area, id_distrito, sector, nivel_db, etiqueta_fuente, descripcion,
                 franja_horaria, x, y, limite_referencia, ilustrativo, latitud, longitud)
            SELECT r.id_reporte, r.id_tipo_fuente, 'Plaza de la Constitución, Huancayo', 'Huancayo',
                   (SELECT id_distrito FROM distritos WHERE ubigeo = '120101'), 'Reporte ciudadano', 74, 'copia', r.descripcion,
                   'Reportado', 50, 50, 70, FALSE, -12.068, -75.21
            FROM reportes_ciudadanos r;
            UPDATE decibelcity_schema SET version = 5
            """);

        using (var upgraded = db.CreateFactory())
        using (var client = upgraded.CreateBrowserClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/hotspots", TestContext.Current.CancellationToken)).StatusCode);
        }

        Assert.Equal(PostgresDatabaseInitializer.SchemaVersion, await db.ScalarAsync<int>("SELECT version FROM decibelcity_schema"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM usuarios"));
        Assert.Equal(0, await db.ScalarAsync<int>("SELECT total_accesos FROM usuarios"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM reportes_ciudadanos"));
        // 3FN: la copia del reporte sale de puntos_criticos y la ubicación pasa a lugares.
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM puntos_criticos"));
        var place = (await db.RowsAsync("SELECT direccion, latitud, longitud FROM lugares")).Single();
        Assert.Equal("Plaza de la Constitución, Huancayo", place[0]);
        Assert.Equal(-12.068, place[1]);
        Assert.Equal(-75.21, place[2]);
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM fn_listar_puntos_criticos()"));
    }

    [Fact]
    public async Task HeartMetrics_AreComputedByDatabaseFunction()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory();
        using var client = factory.CreateBrowserClient();

        await client.RegisterAsync();
        Assert.Equal(1, await db.ScalarAsync<int>("SELECT total_accesos FROM usuarios"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/api/auth/login", TestData.Credentials())).StatusCode);
        Assert.Equal(2, await db.ScalarAsync<int>("SELECT total_accesos FROM usuarios"));
        Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);
        factory.Nominatim.RespondStatus(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);
        var promoter = new System.Text.Json.Nodes.JsonObject { ["recomendacion"] = 10, ["puntuacion"] = 4, ["facilidad"] = 5, ["volveria"] = true };
        var detractor = new System.Text.Json.Nodes.JsonObject { ["recomendacion"] = 5, ["puntuacion"] = 2, ["facilidad"] = 3 };
        var passive = new System.Text.Json.Nodes.JsonObject { ["recomendacion"] = 8, ["puntuacion"] = 5, ["facilidad"] = 4 };
        foreach (var survey in new[] { promoter, detractor, passive })
        {
            Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/feedback", survey)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/visits", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/visits", null)).StatusCode);
        // Una cuenta anterior al periodo y sin acceso reciente: cuenta como usuario inicial perdido.
        await db.ExecuteAsync("""
            INSERT INTO usuarios (id_rol, id_distrito, nombres, apellidos, telefono, direccion, nombre_usuario, password_hash, fecha_registro)
            VALUES ((SELECT id_rol FROM roles_usuario WHERE nombre_rol = 'ciudadano'),
                    (SELECT id_distrito FROM distritos WHERE ubigeo = '120101'),
                    'Luis', 'Rojas', '964000222', 'Jr. Lima 456', 'cuenta.antigua', 'hash-de-prueba', CURRENT_TIMESTAMP - INTERVAL '60 days')
            """);

        var metrics = await (await client.GetAsync("/api/metrics/heart?dias=7", TestContext.Current.CancellationToken)).JsonAsync();

        // Happiness: NPS = %P − %D = 33,3 − 33,3 = 0; CSAT = 2 de 3 satisfechas.
        var happiness = metrics.GetProperty("happiness");
        Assert.Equal(3, happiness.GetProperty("encuestas").GetInt64());
        Assert.Equal(1, happiness.GetProperty("promotores").GetInt64());
        Assert.Equal(1, happiness.GetProperty("detractores").GetInt64());
        Assert.Equal(0m, happiness.GetProperty("nps").GetDecimal());
        Assert.Equal(66.7m, happiness.GetProperty("csat").GetDecimal());
        // Engagement: DAU = MAU = 1 (la cuenta registrada hoy); FU = 1 reporte / 1 usuario activo.
        var engagement = metrics.GetProperty("engagement");
        Assert.Equal(1, engagement.GetProperty("dau").GetInt64());
        Assert.Equal(1, engagement.GetProperty("mau").GetInt64());
        Assert.Equal(100m, engagement.GetProperty("stickiness").GetDecimal());
        Assert.Equal(1m, engagement.GetProperty("frecuencia_uso").GetDecimal());
        // Adoption: TAD = 1 nueva / 1 activa; TC = 1 registro / 2 visitas.
        var adoption = metrics.GetProperty("adoption");
        Assert.Equal(100m, adoption.GetProperty("tasa_adopcion").GetDecimal());
        Assert.Equal(2, adoption.GetProperty("visitantes").GetInt64());
        Assert.Equal(50m, adoption.GetProperty("tasa_conversion").GetDecimal());
        // Retention: UI = 1 (cuenta antigua), UF = 1, UN = 1 → CRR = 0 %, Churn = 100 %.
        var retention = metrics.GetProperty("retention");
        Assert.Equal(1, retention.GetProperty("usuarios_iniciales").GetInt64());
        Assert.Equal(1, retention.GetProperty("usuarios_perdidos").GetInt64());
        Assert.Equal(0m, retention.GetProperty("crr").GetDecimal());
        Assert.Equal(100m, retention.GetProperty("churn").GetDecimal());
        // Task success: 2 intentos, 1 éxito y 1 error.
        var task = metrics.GetProperty("task_success");
        Assert.Equal(2, task.GetProperty("intentos").GetInt64());
        Assert.Equal(1, task.GetProperty("errores").GetInt64());
        Assert.Equal(50m, task.GetProperty("tsr").GetDecimal());
        Assert.Equal(50m, task.GetProperty("tasa_error").GetDecimal());

        // La encuesta y los eventos no guardan relación con la cuenta ni con el reporte.
        var heartColumns = (await db.RowsAsync("""
            SELECT column_name FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name IN ('encuestas_satisfaccion', 'eventos_uso')
            """)).Select(r => (string)r[0]!);
        Assert.DoesNotContain(heartColumns, c => c.Contains("usuario", StringComparison.Ordinal) || c.Contains("reporte", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HeartMetrics_NewAccountsWithoutAccess_AreNotCountedAsLostUsers()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var factory = db.CreateFactory())
        {
            factory.CreateBrowserClient().Dispose();
        }

        // Cuenta creada dentro del periodo sin ultimo_acceso, como las registradas antes de v6.
        await db.ExecuteAsync("""
            INSERT INTO usuarios (id_rol, id_distrito, nombres, apellidos, telefono, direccion, nombre_usuario, password_hash, fecha_registro)
            VALUES ((SELECT id_rol FROM roles_usuario WHERE nombre_rol = 'ciudadano'),
                    (SELECT id_distrito FROM distritos WHERE ubigeo = '120101'),
                    'Ana', 'Soto', '964000333', 'Jr. Real 100', 'cuenta.sin.acceso', 'hash-de-prueba', CURRENT_TIMESTAMP - INTERVAL '2 days')
            """);

        var row = (await db.RowsAsync("SELECT usuarios_iniciales, cuentas_nuevas, usuarios_perdidos, crr, churn FROM fn_metricas_heart(30)")).Single();
        Assert.Equal(0L, row[0]);
        Assert.Equal(1L, row[1]);
        Assert.Equal(0L, row[2]);
        Assert.Null(row[3]);
        Assert.Null(row[4]);
    }

    [Fact]
    public async Task Initialize_UpgradesV6ToV7WithoutLosingData()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var factory = db.CreateFactory())
        using (var client = factory.CreateBrowserClient())
        {
            await client.RegisterAsync();
        }

        await db.ExecuteAsync("UPDATE decibelcity_schema SET version = 6");

        using (var upgraded = db.CreateFactory())
        {
            upgraded.CreateBrowserClient().Dispose();
        }

        Assert.Equal(7, await db.ScalarAsync<int>("SELECT version FROM decibelcity_schema"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM usuarios"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT usuarios_perdidos FROM fn_metricas_heart(30)"));
    }

    [Fact]
    public async Task RegisterFunction_ReturnsEachStatus()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using (var factory = db.CreateFactory())
        {
            factory.CreateBrowserClient().Dispose();
        }

        static string Call(int provincia, string usuario) => $"""
            SELECT estado FROM fn_registrar_usuario(1, {provincia}, (SELECT id_distrito FROM distritos WHERE ubigeo = '120101'),
                'Ana', 'Quispe', '964123456', 'Jr. Ica 123', '{usuario}', 'hash-de-prueba', 'ciudadano')
            """;
        Assert.Equal("district_unavailable", await db.ScalarAsync<string>(Call(2, "ana.fn")));
        Assert.Equal("created", await db.ScalarAsync<string>(Call(1, "ana.fn")));
        Assert.Equal("username_taken", await db.ScalarAsync<string>(Call(1, "ANA.FN")));
        await db.ExecuteAsync("UPDATE roles_usuario SET activo = FALSE");
        Assert.Equal("role_unavailable", await db.ScalarAsync<string>(Call(1, "otra.fn")));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM usuarios"));
    }

    [Fact]
    public async Task Initialize_RejectsUnknownTables()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        await db.ExecuteAsync("CREATE TABLE ajena (id INTEGER)");
        using var factory = db.CreateFactory();

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateBrowserClient());
        Assert.IsType<DatabaseMigrationException>(error.GetBaseException(), exactMatch: false);
    }

    [Fact]
    public async Task AccountAndReportFlow_PersistsOnlyDistrictAndOsmPlace()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory();
        using var client = factory.CreateBrowserClient();

        var profile = await client.RegisterAsync();
        Assert.Equal("Huancayo", profile.GetProperty("nombre_distrito").GetString());
        Assert.Equal("Junín", profile.GetProperty("nombre_departamento").GetString());
        Assert.Equal("ciudadano", profile.GetProperty("rol").GetString());
        Assert.StartsWith("$argon2id$v=19$", await db.ScalarAsync<string>("SELECT password_hash FROM usuarios"), StringComparison.Ordinal);

        var userColumns = (await db.RowsAsync("""
            SELECT column_name FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'usuarios'
            """)).Select(r => (string)r[0]!).ToHashSet();
        Assert.DoesNotContain("id_provincia", userColumns);
        Assert.DoesNotContain("id_departamento", userColumns);

        var duplicate = await client.PostJsonAsync("/api/auth/register", TestData.Registration("ANA.QUISPE"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/api/auth/login", TestData.Credentials(" Ana.Quispe "))).StatusCode);

        var response = await client.PostJsonAsync("/api/reports", TestData.Report());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var receipt = await response.JsonAsync();

        var stored = (await db.RowsAsync($"""
            SELECT r.ubicacion_heredada, f.codigo, r.descripcion, r.nivel_estimado_db, e.codigo_estado, r.id_lugar,
                   r.proveedor_lugar, r.es_historico, r.fecha_hora
            FROM reportes_ciudadanos r JOIN tipos_fuente_ruido f USING (id_tipo_fuente) JOIN estados_reporte e USING (id_estado)
            WHERE r.id_reporte = '{receipt.GetProperty("id").GetString()}'
            """)).Single();
        Assert.Null(stored[0]);
        Assert.Equal("traffic", stored[1]);
        Assert.Equal(74.0, stored[3]);
        Assert.Equal("received", stored[4]);
        Assert.Equal("W813046785", stored[5]);
        Assert.Equal("osm", stored[6]);
        Assert.Equal(false, stored[7]);
        var storedAt = new DateTimeOffset(DateTime.SpecifyKind((DateTime)stored[8]!, DateTimeKind.Utc));
        Assert.Equal(receipt.GetProperty("created_at").GetDateTimeOffset(), storedAt);

        var reportColumns = (await db.RowsAsync("""
            SELECT column_name FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'reportes_ciudadanos'
            """)).Select(r => (string)r[0]!);
        Assert.DoesNotContain(reportColumns, c => c.Contains("usuario", StringComparison.Ordinal));

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT COUNT(*) FROM puntos_criticos WHERE id_punto = '{receipt.GetProperty("id").GetString()}'"));
        var place = (await db.RowsAsync("SELECT proveedor_lugar, id_lugar, direccion FROM lugares")).Single();
        Assert.Equal("osm", place[0]);
        Assert.Equal("W813046785", place[1]);
        Assert.Equal(receipt.GetProperty("location").GetString(), place[2]);
        var storedHotspot = (await db.RowsAsync($"""
            SELECT p.nombre, p.nivel_db, p.ilustrativo, p.latitud, p.longitud, p.sector
            FROM fn_listar_puntos_criticos() p
            WHERE p.id_punto = '{receipt.GetProperty("id").GetString()}'
            """)).Single();
        Assert.Equal(receipt.GetProperty("location").GetString(), storedHotspot[0]);
        Assert.Equal(74.0, storedHotspot[1]);
        Assert.Equal(false, storedHotspot[2]);
        Assert.NotNull(storedHotspot[3]);
        Assert.NotNull(storedHotspot[4]);
        Assert.Equal("Reporte ciudadano", storedHotspot[5]);
    }

    [Fact]
    public async Task Register_RejectsInactiveHierarchyAndMismatchedSelectors()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory();
        using var client = factory.CreateBrowserClient();

        var chupaca = TestData.Registration();
        chupaca["id_distrito"] = await db.ScalarAsync<int>("SELECT id_distrito FROM distritos WHERE ubigeo = '120906'");
        chupaca["id_provincia"] = 1; // Huancayo: no corresponde.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostJsonAsync("/api/auth/register", chupaca)).StatusCode);

        await db.ExecuteAsync("UPDATE provincias SET activo = FALSE WHERE ubigeo = '1201'");
        var catalog = await (await client.GetAsync("/api/territories", TestContext.Current.CancellationToken)).JsonAsync();
        Assert.Equal(124 - 28, catalog.GetProperty("distritos").GetArrayLength());
        var response = await client.PostJsonAsync("/api/auth/register", TestData.Registration());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM usuarios"));

        await db.ExecuteAsync("UPDATE provincias SET activo = TRUE; UPDATE roles_usuario SET activo = FALSE");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostJsonAsync("/api/auth/register", TestData.Registration())).StatusCode);
    }

    [Fact]
    public async Task Login_WithArgonCffiHashInDatabase_RehashesWeakParameters()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory(productionArgon2: true);
        using var client = factory.CreateBrowserClient();
        await db.ExecuteAsync($"""
            INSERT INTO usuarios (id_rol, id_distrito, nombres, apellidos, telefono, direccion, nombre_usuario, password_hash)
            VALUES ((SELECT id_rol FROM roles_usuario WHERE nombre_rol = 'ciudadano'),
                    (SELECT id_distrito FROM distritos WHERE ubigeo = '120101'),
                    'Ana', 'Quispe', '964123456', 'Jr. Ica 123', 'python.debil', '{TestData.ArgonCffiWeakHash}')
            """);

        var response = await client.PostJsonAsync("/api/auth/login", TestData.Credentials("python.debil"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rehashed = await db.ScalarAsync<string>("SELECT password_hash FROM usuarios");
        Assert.StartsWith("$argon2id$v=19$m=65536,t=3,p=4$", rehashed, StringComparison.Ordinal);
        Assert.True(new Argon2PasswordHasher().Verify(rehashed, TestData.Password));
    }

    [Fact]
    public async Task DisabledAccount_CannotUseExistingSessionOrReport()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        using var factory = db.CreateFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        await db.ExecuteAsync("UPDATE usuarios SET activo = FALSE");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/auth/session", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT COUNT(*) FROM reportes_ciudadanos"));
        Assert.Empty(factory.Nominatim.Requests);
    }

    [Fact]
    public async Task SessionSurvivesProfileChangesButNotRestart()
    {
        await using var db = await PostgresSchemaScope.CreateOrSkipAsync();
        string token;
        using (var factory = db.CreateFactory())
        using (var client = factory.CreateBrowserClient())
        {
            await client.RegisterAsync();
            await db.ExecuteAsync("UPDATE usuarios SET nombres = 'Nombre actualizado'");
            var session = await (await client.GetAsync("/api/auth/session", TestContext.Current.CancellationToken)).JsonAsync();
            Assert.Equal("Nombre actualizado", session.GetProperty("nombres").GetString());
            token = factory.Sessions.Create(1);
        }

        using var restarted = db.CreateFactory();
        Assert.Null(restarted.Sessions.Resolve(token));
    }
}
