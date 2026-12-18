using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Services;
using PulseBoardMigration.Security;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

var configuredKeyPath = builder.Configuration["DataProtection:KeysPath"];
var keyPath = string.IsNullOrWhiteSpace(configuredKeyPath)
    ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")
    : configuredKeyPath;
Directory.CreateDirectory(keyPath);
var keyDirectory = new DirectoryInfo(keyPath);
builder.Services.AddDataProtection()
    .SetApplicationName("PulseBoardMigration")
    .PersistKeysToFileSystem(keyDirectory);

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddScoped<SupabaseClientFactory>();
builder.Services.AddScoped<CurrentSessionCookieEvents>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<BoardService>();
builder.Services.AddScoped<IActivityDateStore, SupabaseActivityDateStore>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<ReportingService>();
builder.Services.AddScoped<WorkManagementService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<EnterpriseService>();
builder.Services.AddScoped<BoardOperationsService>();
builder.Services.AddScoped<ISlaAlertStore, SupabaseSlaAlertStore>();
builder.Services.AddScoped<RecurringTaskJob>();
builder.Services.AddScoped<BudgetAlertJob>();
if (builder.Configuration.GetValue<bool>("RecurringTasks:RunInProcess"))
    builder.Services.AddHostedService<ScheduledOperationService<RecurringTaskJob>>();
if (builder.Configuration.GetValue<bool>("BudgetAlerts:RunInProcess"))
    builder.Services.AddHostedService<ScheduledOperationService<BudgetAlertJob>>();

builder.Services.AddScoped<SlaAlertRunner>();
builder.Services.AddScoped<DueReminderService>();
if (builder.Configuration.GetValue<bool>("DueReminders:RunInProcess"))
{
    builder.Services.AddHostedService<DueReminderBackgroundService>();
}
if (builder.Configuration.GetValue<bool>("SlaJob:RunInProcess"))
{
    builder.Services.AddHostedService<SlaAlertBackgroundService>();
}

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});
builder.Services.AddHealthChecks();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Auth/Login";
        options.LogoutPath = "/Auth/Logout";
        options.AccessDeniedPath = "/Auth/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.EventsType = typeof(CurrentSessionCookieEvents);
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(PulsePolicies.AdminOnly, policy => policy.RequireRole("admin"));
    options.AddPolicy(PulsePolicies.ManagerOrAdmin, policy => policy.RequireRole("admin", "manager"));
    options.AddPolicy(PulsePolicies.FinanceAccess, policy => policy.RequireRole("admin", "manager"));
});

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}");

app.Run();
