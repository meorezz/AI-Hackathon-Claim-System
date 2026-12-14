using ClaimsPlatform.NotificationService;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

// Optional, gitignored per-developer overrides (see appsettings.Local.example.json).
// Added last, so it wins over appsettings*.json, user-secrets and environment variables.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Services.AddDbContext<NotificationDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));
builder.Services.AddSingleton<INotificationSender, LoggingNotificationSender>();   // swap for SES/SendGrid/Twilio
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<NotificationConsumer>();
builder.Build().Run();
