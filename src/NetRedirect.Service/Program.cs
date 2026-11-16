
using NetRedirect.Service;
using NetRedirect.Service.Logging;

var builder = Host.CreateApplicationBuilder(args);

var logDirectory = Path.Combine(
    AppContext.BaseDirectory,
    "logs");

builder.Logging.AddProvider(
    new FileLoggerProvider(logDirectory));

builder.Services.AddHostedService<Worker>();

var host = builder.Build();

host.Run();
