using System.Text.Json.Serialization;
using MotorWatch.Service;
using MotorWatch.Service.Data;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("MotorWatch")
    ?? throw new InvalidOperationException("Set ConnectionStrings:MotorWatch.");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services =>
    new Database(connectionString, services.GetRequiredService<ILogger<Database>>()));
builder.Services.AddSingleton<MotorRepository>();
builder.Services.AddSingleton<ReadingProcessor>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Mqtt").Get<MqttOptions>() ?? new MqttOptions());
builder.Services.AddHostedService<MqttListener>();
builder.Services.AddHostedService<MaintenanceWorker>();
builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();
await app.Services.GetRequiredService<Database>().InitializeAsync();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/dashboard", (MotorRepository repository, TimeProvider time) =>
    repository.GetDashboardAsync(time.GetUtcNow().UtcDateTime, historyLength: TimeSpan.FromMinutes(5)));

app.Run();

// Lets the tests start the app.
public partial class Program;
