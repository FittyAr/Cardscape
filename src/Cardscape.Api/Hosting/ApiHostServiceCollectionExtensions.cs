using Cardscape.Api.BackgroundJobs;
using Cardscape.Api.Extensions;
using Cardscape.Api.Observability;
using Cardscape.Api.OpenApi;
using Cardscape.Api.Realtime;
using Cardscape.Application.Abstractions.Realtime;
using Cardscape.Application.DependencyInjection;
using Cardscape.Infrastructure.DependencyInjection;
using Cardscape.Infrastructure.Logging;
using Cardscape.Mcp.Extensions;
using Cardscape.Mcp.Realtime;
using Cardscape.Seeder.DependencyInjection;

namespace Cardscape.Api.Hosting;

internal static class ApiHostServiceCollectionExtensions
{
    private static readonly string[] SupportedCultureNames = ["en", "es", "es-AR"];

    public static WebApplicationBuilder AddCardscapeApiHost(this WebApplicationBuilder builder)
    {
        // ── JSON options ───────────────────────────────────────────
        // Enums have one wire representation: camel-case names. Numeric
        // enum values are an implementation detail and are rejected so
        // reordering a CLR enum cannot silently change the API contract.
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(
                new System.Text.Json.Serialization.JsonStringEnumConverter(
                    System.Text.Json.JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        });

        // ── Logging ────────────────────────────────────────────────
        // Serilog is wired before every other service so config
        // providers, EF Core, the hosted background dispatcher, and
        // the rest of the request pipeline all see the structured
        // logger. Browser logs remain local to the client; server
        // sinks receive only telemetry produced in trusted processes.
        builder.UseCardscapeSerilog(ServiceType.Api);
        builder.Services.AddApiObservability(builder.Configuration);
        builder.Services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>(DatabaseHealthCheck.Name, tags: ["ready"]);

        // ── Services ─────────────────────────────────────────────
        // Native .NET 10+ OpenAPI document generation
        // (Microsoft.AspNetCore.OpenApi). The generator emits the
        // document at /openapi/v1.json when MapOpenApi() is called
        // (Development only) and uses the type's full name as the
        // schema id, so the nested `private record class RenameBody`
        // types in endpoint classes no longer collide — the
        // Swashbuckle-era CustomSchemaIds workaround is gone. The
        // Bearer security scheme is contributed by
        // BearerSecuritySchemeTransformer; Scalar renders the
        // "Authorize" button and the padlock on every endpoint that
        // goes through RequireAuthorization() without any further
        // wiring.
        builder.Services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
            options.AddDocumentTransformer<CardBodySchemasTransformer>();
            options.AddDocumentTransformer<WebhookEventsSchemaTransformer>();
        });
        builder.Services.AddValidation();

        // ── Localization (i18n) ──────────────────────────────────────
        // Resources live in src/Cardscape.Web/Resources; the API
        // (which hosts the Blazor WASM client and the server-rendered
        // fallbacks) also registers the localization services so an
        // IStringLocalizer<SharedResource> resolved inside an endpoint
        // returns the same culture-aware text the Web client picked.
        // Supported cultures mirror the Web project; default is "en".
        builder.Services.AddLocalization();
        builder.Services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(options =>
        {
            string[] supported = SupportedCultureNames;
            options.DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture("en");
            options.SupportedCultures = supported.Select(c => new System.Globalization.CultureInfo(c)).ToList();
            options.SupportedUICultures = supported.Select(c => new System.Globalization.CultureInfo(c)).ToList();
            options.RequestCultureProviders =
            [
                new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider(),
                new Microsoft.AspNetCore.Localization.QueryStringRequestCultureProvider(),
            ];
        });

        builder.Services.AddCardscapeApplication(typeof(Program).Assembly);
        builder.Services.AddCardscapeInfrastructure(builder.Configuration);
        builder.Services.AddApiAuthentication(builder.Configuration);

        // ── Seeder (optional, feature-gated) ────────────────────────
        // Registered unconditionally so the lifetime graph
        // (singleton SeedRunner, singleton SeedReport, transient
        // steps) is consistent across runs. The toggle
        // (Cardscape:Seeder:Enabled) is read at request time so
        // flipping it requires only a config reload / restart.
        // The Seeder is a headless library; the /admin/seeder UI
        // lives in Cardscape.Web (Blazor WASM) which polls the
        // /api/admin/seeder/* JSON surface this project exposes.
        builder.Services.AddCardscapeSeeder(builder.Configuration);

        // ── Real-time (SignalR + MCP) ──────────────────────────────────
        // Subscribed clients join board:{boardId} on demand. The
        // DomainEventBroadcaster (static Wolverine handlers in
        // Cardscape.Api.Realtime) bridges domain events from the
        // Wolverine bus to the IBoardNotifier, which fans out to every
        // SignalR connection in the matching group and, in parallel,
        // pings the MCP process so AI clients that have subscribed to
        // the matching board://{id} resource receive a
        // notifications/resources/updated push. The MCP is reached
        // through a typed HttpClient; the URL and shared secret are
        // configured the same way as the reverse path
        // (Cardscape:Mcp:BaseUrl + Internal:Secret).
        builder.Services.AddSignalR();

        // Built-in MCP server (ADR 0015). The API's own domain-event
        // broadcasters already push every change to SignalR, so the
        // tools' explicit push is a no-op in-process.
        builder.Services.AddCardscapeMcpServer();
        builder.Services.AddSingleton<IBoardPushClient, InProcessBoardPushClient>();
        builder.Services.AddSingleton<IBoardNotifier, CompositeBoardNotifier>();
        builder.Services.AddSingleton<HttpMcpResourceNotifier>();
        builder.Services.AddSingleton<McpSubscriptionsClient>();
        builder.Services.AddHttpClient("Cardscape.Mcp", client =>
        {
            string? mcpBaseUrl = builder.Configuration["Cardscape:Mcp:BaseUrl"]
                ?? builder.Configuration["Mcp:BaseUrl"]
                ?? Environment.GetEnvironmentVariable("CARDS_CAPE__MCP__BASEURL")
                ?? "http://localhost:5292/";
            client.BaseAddress = new Uri(mcpBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(5);
        });

        // ── Background job dispatcher (v0.7) ────────────────────────────
        // Polls the background_jobs table for due work and dispatches it
        // through Wolverine. See BackgroundJobDispatcherService for the
        // concurrency story.
        builder.Services.AddCardscapeBackgroundJobDispatcher(o =>
        {
            o.PollInterval = TimeSpan.FromSeconds(2);
            o.BatchSize = 10;
        });
        return builder;
    }
}
