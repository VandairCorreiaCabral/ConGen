using ConGen.CryoTanks.EndPoints;

using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Swagger (Swashbuckle)
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ConGen CryoTanks API",
        Version = "v1",
        Description = "Endpoints para gerenciamento de tanques de criopreservação"
    });
});

var app = builder.Build();

// Swagger UI
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "ConGen CryoTanks API v1");
        options.RoutePrefix = "api-docs"; // UI acessível em /api-docs
    });

    // Redireciona raiz para a UI
    app.MapGet("/", () => Results.Redirect("/api-docs"));
}

// Endpoints do microserviço
app.MapCryoTanksEndpoints();

app.Run();