using Chubb.Application;
using Chubb.Infrastructure;
using Chubb.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, publishOutbox: false);
builder.Services.AddHostedService<PolicyEventsConsumer>();
builder.Build().Run();
