using System.Net.Http.Headers;
using Cardscape.Web;
using Cardscape.Web.Logging;
using Cardscape.Web.Resources;
using Cardscape.Web.Services;
using Cardscape.Web.Services.Api;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Radzen;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// ── Logging ────────────────────────────────────────────────
// Serilog routes every ILogger<T> in the client to the browser
// console and development tools. Browser events deliberately
// stay client-side: relaying arbitrary client messages and
// properties would create a PII and log-injection surface.
builder.UseCardscapeBrowserSerilog();

// ── Configuration (reads from wwwroot/appsettings.json) ─────────────
// Resolve the API base URL with a sane default. The Blazor WASM client and
// the API are served from the same origin in the self-hosted Docker setup,
// so leaving `ApiBaseUrl` empty (the new default) means "same origin as the
// document" and uses the document base address (`HostEnvironment.BaseAddress`)
// as the HttpClient BaseAddress. Operators running a split-origin deploy
// (Blazor WASM on one host, API on another) still set the full URL here
// (e.g. `"https://api.example.com/"`).
string configuredApiBaseUrl = builder.Configuration["ApiBaseUrl"]?.Trim() ?? string.Empty;
if (string.IsNullOrEmpty(configuredApiBaseUrl))
{
    configuredApiBaseUrl = builder.HostEnvironment.BaseAddress;
}
string apiBaseUrl = configuredApiBaseUrl;

// ── Radzen component services + theme service ───────────────────────
// The cookie theme service persists the user's theme choice (default
// / dark / humanistic / material) in a cookie so it survives reloads
// and is available before the first render. It also feeds the
// `<RadzenTheme>` tag in index.html via `ThemeService.SetTheme` from
// the cookie if one is present.
builder.Services.AddRadzenComponents();
builder.Services.AddRadzenCookieThemeService(options =>
{
    options.Name = "CardscapeTheme";
    options.Duration = TimeSpan.FromDays(365);
});

// ── Appearance preferences (v1.2.0 theming) ──────────────────────────
// UserPreferencesService is the single source of truth for the
// chosen (theme, mode) pair on the Blazor side. It coordinates
// between the Radzen cookie service (anonymous users + write-
// through cache) and the server-side API (logged-in users).
// Singleton because the theme is global state, not per-circuit.
builder.Services.AddScoped<IUserPreferencesApiClient, UserPreferencesApiClient>();
builder.Services.AddScoped<UserPreferencesService>();

// ── Localization (i18n) ──────────────────────────────────────────────
// Resources live under src/Cardscape.Web/Resources (SharedResource.resx
// and per-culture variants like SharedResource.es.resx).
//
// IMPORTANT: `ResourcesPath` is intentionally left as the empty string.
// The .NET 10 `ResourceManagerStringLocalizerFactory` computes the
// resource base name as
//   `{RootNamespace}.{ResourcesPath}.{TypeFullName − RootNamespace}`.
// With our setup (RootNamespace=`Cardscape.Web`, type in
// `Cardscape.Web.Resources`, default `ResourcesPath="Resources"`) the
// factory looks for `Cardscape.Web.Resources.Resources.SharedResource`
// — a manifest that does not exist, because the .NET SDK embeds the
// compiled .resx as `Cardscape.Web.Resources.SharedResource.resources`
// (i.e. the type's full name with no `ResourcesPath` prefix). The
// localizer swallows the `MissingManifestResourceException` and
// returns the resource key as the value, which is why the UI showed
// `AuthSignIn`, `AppName`, `HomePointBoardsTitle`, … instead of the
// actual translations. Setting `ResourcesPath=""` short-circuits the
// prefix and the localizer uses the type's full name as-is, which
// matches the SDK's manifest name. See
// `docs/i18n/02-translation-workflow.md` for the planned move to
// JSON-based localization (which uses `ResourcesPath` differently
// and will need its own configuration).
builder.Services.AddLocalization(options =>
{
    options.ResourcesPath = string.Empty;
});

// ── Culture switcher (D7 — v1.2.0 plan, G12 follow-up) ──────────────
// The picker fetches SharedResource.{culture}.resx static web assets
// and populates an in-memory dictionary; the HttpBackedStringLocalizer
// reads from that dictionary and falls back to the embedded English
// strings for the first render. This sidesteps the Blazor WASM
// culture-change-detection overlay (see
// src/Cardscape.Web/Services/CultureSwitcher.cs for the full
// rationale). The picker is a singleton; the localizer wraps the
// standard StringLocalizer<SharedResource> for the fallback path.
//
// BETA-8-UI-#3 + BETA-8-UI-#9 — see test-results/r8/r8-report.md.
// The wrapper localizer is registered for BOTH the generic
// (IStringLocalizer<SharedResource>, which every component
// injects) and the non-generic (IStringLocalizer) flavours. The
// previous registration only mapped the non-generic interface
// (and the bare class), so the generic-resolution path bypassed
// the wrapper and every @L["…"] expression kept rendering the
// embedded English string even after the picker called
// SetCultureAsync("es"). The persistence half of #9 is fixed by
// the same wiring: the wrapper reads from the singleton
// CultureSwitcher dictionary, which InitializeAsync hydrates
// from localStorage on first render.
builder.Services.AddSingleton<Cardscape.Web.Services.CultureSwitcher>();
builder.Services.AddHttpClient("Cardscape.Resources", client =>
{
    // Same-origin; the base address is the page origin. We
    // explicitly set BaseAddress to a relative URL on the
    // server so the dev server's HTTPS proxy and the
    // production static-asset path both resolve.
    client.BaseAddress = new Uri(builder.HostEnvironment.BaseAddress);
});
// BETA-9-UI-#1 — see test-results/r9/r9-report.md.
// The R8-#3 fix removed the underlying `StringLocalizer<SharedResource>`
// registration and the wrapper's constructor still asks for
// `IStringLocalizer<SharedResource>`, which is now mapped to the wrapper
// itself. DI throws a circular-dependency error at start-up and every
// Blazor page renders the "An unhandled error has occurred" overlay
// before the user sees anything.
//
// Fix: register the framework's `StringLocalizer<SharedResource>` as
// its concrete type (NOT under the IStringLocalizer<SharedResource>
// interface) and inject the concrete type into the wrapper. The
// interface registrations below then map the public surface to the
// wrapper without the cycle.
builder.Services.AddSingleton<Microsoft.Extensions.Localization.StringLocalizer<SharedResource>>();
builder.Services.AddSingleton<Cardscape.Web.Services.HttpBackedStringLocalizer<SharedResource>>();
builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>(sp =>
    sp.GetRequiredService<Cardscape.Web.Services.HttpBackedStringLocalizer<SharedResource>>());
builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizer>(sp =>
    sp.GetRequiredService<Cardscape.Web.Services.HttpBackedStringLocalizer<SharedResource>>());

// ── Auth + state providers ───────────────────────────────────────────
builder.Services.AddAuthorizationCore(options =>
{
    // BETA-A7-007 — see test-results/beta/reports/A7-advanced.md.
    // The Blazor WASM side mirrors the API's AdminOnly policy:
    // the requirement reads the `is_admin` claim surfaced by
    // AuthStateProvider.DecodeJwtClaims and accepts only when
    // the value is the string "true". Without this, the admin
    // pages were protected only by `[Authorize]` and any
    // authenticated user could navigate to /admin/mcp-subscriptions.
    options.AddPolicy("AdminOnly", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(ctx =>
        {
            System.Security.Claims.Claim? claim = ctx.User.FindFirst("is_admin");
            return claim is not null && string.Equals(claim.Value, "true", StringComparison.Ordinal);
        });
    });
});
builder.Services.AddSingleton<TokenStore>();
builder.Services.AddSingleton<AuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<AuthStateProvider>());
builder.Services.AddScoped<AuthService>();

// ── HTTP client to the API ───────────────────────────────────────────
builder.Services.AddTransient<AuthTokenHandler>();
builder.Services.AddHttpClient("Cardscape.Api", (sp, client) =>
{
    client.BaseAddress = new Uri(apiBaseUrl);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
})
.AddHttpMessageHandler<AuthTokenHandler>();

// ── Typed API clients (one per resource) ────────────────────────────
builder.Services.AddScoped<IWorkspacesApiClient, WorkspacesApiClient>();
builder.Services.AddScoped<IBoardsApiClient, BoardsApiClient>();
builder.Services.AddScoped<IListsApiClient, ListsApiClient>();
builder.Services.AddScoped<ICardsApiClient, CardsApiClient>();
builder.Services.AddScoped<ILabelsApiClient, LabelsApiClient>();
builder.Services.AddScoped<ICommentsApiClient, CommentsApiClient>();
builder.Services.AddScoped<ISecurityApiClient, SecurityApiClient>();
builder.Services.AddScoped<IInvitationsApiClient, InvitationsApiClient>();
builder.Services.AddScoped<INotificationsApiClient, NotificationsApiClient>();
builder.Services.AddScoped<IAutomationApiClient, AutomationApiClient>();
builder.Services.AddScoped<IGoogleCalendarApiClient, GoogleCalendarApiClient>();
builder.Services.AddScoped<IScimApiClient, ScimApiClient>();
builder.Services.AddScoped<IDashboardsApiClient, DashboardsApiClient>();
builder.Services.AddScoped<ISamlApiClient, SamlApiClient>();
builder.Services.AddScoped<IBoardExtensionsApiClient, BoardExtensionsApiClient>();
builder.Services.AddScoped<ICustomFieldsApiClient, CustomFieldsApiClient>();
builder.Services.AddScoped<IActivitiesApiClient, ActivitiesApiClient>();
builder.Services.AddScoped<IVotingApiClient, VotingApiClient>();
builder.Services.AddScoped<IChecklistsApiClient, ChecklistsApiClient>();
builder.Services.AddScoped<IRecurrenceApiClient, RecurrenceApiClient>();
builder.Services.AddScoped<IOAuthAppsApiClient, OAuthAppsApiClient>();
builder.Services.AddScoped<IAiApiClient, AiApiClient>();
builder.Services.AddScoped<ISlackApiClient, SlackApiClient>();
builder.Services.AddScoped<IGitHubApiClient, GitHubApiClient>();
builder.Services.AddScoped<IWebhooksApiClient, WebhooksApiClient>();
builder.Services.AddScoped<IEmailIntegrationApiClient, EmailIntegrationApiClient>();
builder.Services.AddScoped<IMcpSubscriptionsApiClient, McpSubscriptionsApiClient>();
builder.Services.AddScoped<IAdminUsersApiClient, AdminUsersApiClient>();
builder.Services.AddScoped<IAuditApiClient, AuditApiClient>();
builder.Services.AddScoped<IEmailVerificationApiClient, EmailVerificationApiClient>();
builder.Services.AddScoped<IAccountApiClient, AccountApiClient>();
builder.Services.AddSingleton<PasswordChangeGate>();
builder.Services.AddSingleton<Cardscape.Web.Services.KeyboardShortcuts>();
builder.Services.AddScoped<Cardscape.Web.Services.AttachmentImageCache>();
// Seeder admin surface — the page lives in
// Cardscape.Web (this project), the JSON endpoints it
// polls live in Cardscape.Api. The page itself is
// gated on the server's Cardscape:Seeder:Enabled
// toggle; when the flag is off, every JSON endpoint
// returns 404 and the page hides the action buttons.
builder.Services.AddScoped<ISeederApiClient, SeederApiClient>();
// BUG-A6-001 — see test-results/beta/reports/A6-views.md. The
// topbar search input in Shared/TopbarSearch.razor needs an API
// client to call /api/search. The endpoint existed on the
// server; the Web side just never bound a client to it.
builder.Services.AddScoped<ISearchApiClient, SearchApiClient>();

// BUG-A5-002 — the attachments surface is new in this pass;
// the client fronts the multipart upload, list, download and
// delete endpoints.
builder.Services.AddScoped<IAttachmentsApiClient, AttachmentsApiClient>();
builder.Services.AddScoped<IImportsApiClient, ImportsApiClient>();

builder.Services.AddScoped<SetupApiClient>();
// Scoped like SetupApiClient (one scope per tab in WebAssembly): the
// router gate and the setup wizard share one cached status.
builder.Services.AddScoped<SetupStatusState>();
builder.Services.AddScoped<IAdminSettingsApiClient, AdminSettingsApiClient>();
// Transient: one editing session per page instance. The layout can remount
// the page (culture change); a shared editor would let an older load replace
// the draft the visible form is bound to.
builder.Services.AddTransient<Cardscape.Web.Components.AdminSettings.AdminSettingsEditor>();
builder.Services.AddSingleton<InstanceSettingsState>();

// ── Real-time (SignalR client) ──────────────────────────────
builder.Services.AddScoped<BoardHubClient>();

WebAssemblyHost host = builder.Build();

// Server errors carry a machine code; show them in the UI language.
Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> errorLocalizer =
    host.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>();
ApiErrorTranslator.Lookup = key =>
{
    Microsoft.Extensions.Localization.LocalizedString text = errorLocalizer[key];
    return text.ResourceNotFound ? null : text.Value;
};

await host.RunAsync();
