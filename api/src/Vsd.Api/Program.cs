using Vsd.Ai;
using Vsd.Api;
using Vsd.Api.Endpoints;
using Vsd.Compiler;
using Vsd.Dataverse;
using Vsd.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddVsdPersistence(builder.Configuration);
builder.Services.AddVsdDataverse(builder.Configuration);
builder.Services.AddDataverseSettings(builder.Configuration, builder.Environment);
builder.Services.AddVsdCompiler();
builder.Services.AddVsdAi(builder.Configuration, builder.Environment.ContentRootPath);

var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration);

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", version = typeof(Program).Assembly.GetName().Version?.ToString() }));
app.MapServiceEndpoints();
app.MapDefinitionEndpoints();
app.MapDataverseEndpoints();
app.MapDataverseSettingsEndpoints();
app.MapSimulationEndpoints();
app.MapAiEndpoints();

app.Run();

public partial class Program;
