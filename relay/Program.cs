using FormInbox.Relay.Dataverse;
using FormInbox.Relay.Intake;
using FormInbox.Relay.Storage;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();

// Logs reach Application Insights through the Functions host; no worker-side SDK needed.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => RelayStorage.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(sp => DataverseClient.FromConfiguration(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ILogger<DataverseClient>>()));
builder.Services.AddSingleton<WebFormCache>();
builder.Services.AddSingleton<RateLimiter>();
builder.Services.AddSingleton<IntakeHandler>();

builder.Build().Run();
