using ClaimsPlatform.NotificationService;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContext<NotificationDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));
builder.Services.AddSingleton<INotificationSender, LoggingNotificationSender>();   // swap for SES/SendGrid/Twilio
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<NotificationConsumer>();
builder.Build().Run();
