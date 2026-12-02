using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using DecibelCity.Api.Configuration;
using DecibelCity.Api.Models.Dtos;
using DecibelCity.Api.Tests.Infrastructure;

namespace DecibelCity.Api.Tests.Http;

/// <summary>Métricas HEART: encuesta anónima, eventos de envío, accesos y agregados.</summary>
public sealed class HeartApiTests
{
    private static JsonObject Survey() => new()
    {
        ["recomendacion"] = 9,
        ["puntuacion"] = 5,
        ["facilidad"] = 4,
        ["volveria"] = true,
        ["comentario"] = "  Muy útil para mi barrio  ",
    };

    [Fact]
    public async Task Feedback_WithoutSession_Is401()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        var response = await client.PostJsonAsync("/api/feedback", Survey());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(factory.Heart.Surveys);
    }

    [Fact]
    public async Task Feedback_FromForeignOrigin_Is403()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        var response = await client.PostJsonAsync("/api/feedback", Survey(), origin: "https://ajeno.test");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(factory.Heart.Surveys);
    }

    [Fact]
    public async Task Feedback_WithSession_StoresAnonymousSurvey()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        var response = await client.PostJsonAsync("/api/feedback", Survey(), origin: TestOptions.Frontend);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        var stored = Assert.Single(factory.Heart.Surveys);
        Assert.Equal(9, stored.Recomendacion);
        Assert.Equal(5, stored.Puntuacion);
        Assert.Equal(4, stored.Facilidad);
        Assert.True(stored.Volveria);
        Assert.Equal("Muy útil para mi barrio", stored.Comentario);
    }

    [Theory]
    [InlineData("""{"recomendacion":8,"puntuacion":0,"facilidad":3}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":6,"facilidad":3}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":"5","facilidad":3}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":4.5,"facilidad":3}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":4}""")]
    [InlineData("""{"puntuacion":4,"facilidad":3}""")]
    [InlineData("""{"recomendacion":11,"puntuacion":4,"facilidad":3}""")]
    [InlineData("""{"recomendacion":-1,"puntuacion":4,"facilidad":3}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":4,"facilidad":3,"volveria":"si"}""")]
    [InlineData("""{"recomendacion":8,"puntuacion":4,"facilidad":3,"id_usuario":1}""")]
    public async Task Feedback_InvalidBody_Is422(string body)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        var response = await client.PostJsonAsync("/api/feedback", JsonNode.Parse(body));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(factory.Heart.Surveys);
    }

    [Fact]
    public async Task Feedback_LongComment_Is422()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();
        var survey = Survey();
        survey["comentario"] = new string('a', 301);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostJsonAsync("/api/feedback", survey)).StatusCode);
    }

    [Fact]
    public async Task Feedback_IsRateLimitedPerIp()
    {
        using var factory = new ApiFactory { Options = TestOptions.Create() with { RateLimit = new RateLimitOptions { FeedbackPerMinute = 2, RegisterPerMinute = 10 } } };
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/feedback", Survey())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/feedback", Survey())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostJsonAsync("/api/feedback", Survey())).StatusCode);
    }

    [Fact]
    public async Task Report_RecordsAttemptAndSuccessEvents()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();

        Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);

        Assert.Equal([UsageEvents.ReportAttempted, UsageEvents.ReportSent], factory.Heart.Events.ToArray());
    }

    [Fact]
    public async Task Report_RejectedByNominatim_RecordsFailure()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();
        factory.Nominatim.RespondStatus(HttpStatusCode.ServiceUnavailable);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);

        Assert.Equal([UsageEvents.ReportAttempted, UsageEvents.ReportFailed], factory.Heart.Events.ToArray());
    }

    [Fact]
    public async Task Report_WithoutSession_RecordsNoEvents()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);

        Assert.Empty(factory.Heart.Events);
    }

    [Fact]
    public async Task TrackingFailures_NeverChangeReportOrLoginResponses()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();
        factory.Heart.FailTracking = true;

        Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync("/api/reports", TestData.Report())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/api/auth/login", TestData.Credentials())).StatusCode);
        Assert.Single(factory.Noise.Reports);
    }

    [Fact]
    public async Task Login_RecordsAccess()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        var profile = await client.RegisterAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/api/auth/login", TestData.Credentials())).StatusCode);

        Assert.Equal([profile.GetProperty("id_usuario").GetInt32()], factory.Heart.Accesses.ToArray());
    }

    [Fact]
    public async Task Metrics_ReturnsAggregatesInSnakeCase()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();
        await client.RegisterAsync();
        await client.PostJsonAsync("/api/reports", TestData.Report());
        await client.PostJsonAsync("/api/feedback", Survey());

        var response = await client.GetAsync("/api/metrics/heart?dias=7", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=60", response.Headers.CacheControl!.ToString());
        var body = await response.JsonAsync();
        Assert.Equal(7, body.GetProperty("dias").GetInt32());
        var happiness = body.GetProperty("happiness");
        Assert.Equal(1, happiness.GetProperty("encuestas").GetInt64());
        Assert.Equal(100m, happiness.GetProperty("nps").GetDecimal());
        Assert.Equal(100m, happiness.GetProperty("csat").GetDecimal());
        Assert.Equal(100m, body.GetProperty("task_success").GetProperty("tsr").GetDecimal());
        Assert.Equal(0m, body.GetProperty("task_success").GetProperty("tasa_error").GetDecimal());
        foreach (var name in new[] { "dau", "mau", "stickiness", "acciones", "usuarios_activos", "frecuencia_uso" })
        {
            Assert.True(body.GetProperty("engagement").TryGetProperty(name, out _), name);
        }

        foreach (var name in new[] { "usuarios_iniciales", "usuarios_finales", "usuarios_nuevos", "usuarios_perdidos", "crr", "churn" })
        {
            Assert.True(body.GetProperty("retention").TryGetProperty(name, out _), name);
        }
        Assert.DoesNotContain("comentario", body.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dias=6")]
    [InlineData("dias=366")]
    [InlineData("dias=abc")]
    public async Task Metrics_InvalidDays_Is422(string query)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        var response = await client.GetAsync($"/api/metrics/heart?{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Metrics_DefaultsToThirtyDays()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        var body = await (await client.GetAsync("/api/metrics/heart", TestContext.Current.CancellationToken)).JsonAsync();

        Assert.Equal(30, body.GetProperty("dias").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("task_success").GetProperty("tsr").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("happiness").GetProperty("nps").ValueKind);
    }

    [Fact]
    public async Task Visit_IsAnonymousAndCounted()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        var response = await client.PostJsonAsync("/api/visits", null, origin: TestOptions.Frontend);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([UsageEvents.Visit], factory.Heart.Events.ToArray());
        var metrics = await (await client.GetAsync("/api/metrics/heart", TestContext.Current.CancellationToken)).JsonAsync();
        Assert.Equal(1, metrics.GetProperty("adoption").GetProperty("visitantes").GetInt64());
    }

    [Fact]
    public async Task Visit_FromForeignOrigin_Is403()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostJsonAsync("/api/visits", null, origin: "https://ajeno.test")).StatusCode);
        Assert.Empty(factory.Heart.Events);
    }

    [Fact]
    public async Task Visit_IsRateLimitedPerIp()
    {
        using var factory = new ApiFactory { Options = TestOptions.Create() with { RateLimit = new RateLimitOptions { VisitsPerMinute = 1 } } };
        using var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/visits", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostJsonAsync("/api/visits", null)).StatusCode);
    }
}
