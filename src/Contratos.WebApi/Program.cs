using System.Text;
using System.Text.Json.Serialization;
using Contratos.Application.Configuration;
using Contratos.Application.Contratos.ContratarServicio;
using Contratos.Application.Ports;
using Contratos.Infrastructure.Messaging;
using Contratos.Infrastructure.Persistence;
using Contratos.Infrastructure.Persistence.Repositories;
using Contratos.Infrastructure.Tareas;
using Contratos.WebApi.Middleware;
using Contratos.WebApi.ServiceDiscovery;
using Joseco.DDD.Core.Abstractions;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    // §12.11 del maestro: enums como string en mayúsculas, propiedades en
    // camelCase. Sin el converter, un cuerpo como {"tipo":"CATERING"} se
    // rechaza con 400 antes de llegar al handler.
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// S21: el reloj del negocio es inyectable; los tests lo reemplazan por uno fijo.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<ContratosDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("ContratosDatabase")));

builder.Services.AddScoped<IContratoRepository, ContratoRepository>();
builder.Services.AddScoped<IFacturaRepository, FacturaRepository>();
builder.Services.AddScoped<IControlAdicionalRepository, ControlAdicionalRepository>();
builder.Services.AddScoped<IServicioCatalogoRepository, ServicioCatalogoRepository>();
builder.Services.AddScoped<IPacienteConocidoStore, PacienteConocidoStore>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// SISTEMA.md §10.6 (Módulo 5): RabbitMQ con Transactional Outbox para publicar
// y un consumidor con inbox idempotente en lugar de POST /api/integracion/*.
builder.Services.AddMensajeria(builder.Configuration);

// Los handlers inyectan FacturacionOptions directamente, no IOptions<T>: se
// liga la sección de configuración y además se expone la instancia resuelta.
builder.Services.Configure<FacturacionOptions>(
    builder.Configuration.GetSection(FacturacionOptions.SeccionConfiguracion));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<FacturacionOptions>>().Value);

// S22: plazo de la saga de catering; S16/S22: proceso programado (timeout y cierre diario).
builder.Services.Configure<SagaOptions>(builder.Configuration.GetSection(SagaOptions.SeccionConfiguracion));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<SagaOptions>>().Value);
builder.Services.Configure<TareasOptions>(builder.Configuration.GetSection(TareasOptions.SeccionConfiguracion));
builder.Services.AddHostedService<TareasProgramadasBackgroundService>();

// Doble escaneo (§17 fase 5 del DESIGN): los command handlers viven en
// Contratos.Application, los cinco query handlers en Contratos.Infrastructure
// (§12.8 del maestro). Sin el segundo assembly, toda consulta responde
// "No handler registered".
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(
    typeof(ContratarServicioCommand).Assembly,
    typeof(ContratosDbContext).Assembly));

// Seguridad (Módulo 5): el token lo emite el API Gateway (POST /auth/login) y
// aquí se vuelve a validar con el mismo secreto, issuer y audience, para que
// nadie se salte el Gateway llamando directo a este puerto. El rol viaja en el
// claim "rol".
var jwt = builder.Configuration.GetSection("Jwt");
var jwtSecret = jwt["Secret"]
    ?? throw new InvalidOperationException("Falta configurar Jwt:Secret (variable de entorno Jwt__Secret).");
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt["Issuer"],
            ValidAudience = jwt["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            RoleClaimType = "rol",
            NameClaimType = "name",
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        // DESIGN.md §13.4 (S19): 401 y 403 también responden {codigo, mensaje}.
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await RespuestasDeError.EscribirAsync(context.Response, StatusCodes.Status401Unauthorized,
                    "NO_AUTENTICADO", "Se requiere un token válido emitido por el API Gateway.");
            },
            OnForbidden = context => RespuestasDeError.EscribirAsync(context.Response, StatusCodes.Status403Forbidden,
                "ACCESO_DENEGADO", "El rol del usuario no permite esta operación."),
        };
    });

// DESIGN.md §13.4 (S19): un cuerpo, query o valor de ruta que no se puede
// leer responde 400 {codigo, mensaje}, no un ProblemDetails.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
    options.InvalidModelStateResponseFactory = context =>
    {
        var detalle = context.ModelState
            .Where(e => e.Value?.Errors.Count > 0)
            .Select(e => e.Key)
            .FirstOrDefault();
        var mensaje = string.IsNullOrEmpty(detalle)
            ? "La solicitud no es válida."
            : $"El campo '{detalle}' no tiene un valor válido.";
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new { codigo = "SOLICITUD_INVALIDA", mensaje });
    });
builder.Services.AddAuthorization();

// Service Discovery: se registra en Consul con health check a GET /health.
builder.Services.AddHealthChecks().AddDbContextCheck<ContratosDbContext>();
builder.Services.RegisterServiceToServiceDiscovery(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// §12.12 del maestro: migraciones automáticas en Development, resolviendo el
// DbContext desde un scope antes del pipeline HTTP. En Docker se activan con
// Database:MigrarAlArrancar (el contenedor corre en Production).
if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Database:MigrarAlArrancar", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ContratosDbContext>().Database.Migrate();
}

// Primero del pipeline: traduce cualquier fallo de abajo a {codigo, mensaje}
// una sola vez (§12.1 del maestro, S19).
app.UseMiddleware<ExceptionHandlingMiddleware>();

// S19: los errores del framework sin cuerpo (ruta inexistente, método no
// permitido) también responden {codigo, mensaje}.
app.UseStatusCodePages(async context =>
{
    var response = context.HttpContext.Response;
    var (codigo, mensaje) = response.StatusCode switch
    {
        StatusCodes.Status404NotFound => ("RECURSO_NO_ENCONTRADO", "El recurso solicitado no existe."),
        StatusCodes.Status405MethodNotAllowed => ("METODO_NO_PERMITIDO", "El método HTTP no está permitido en este recurso."),
        StatusCodes.Status415UnsupportedMediaType => ("SOLICITUD_INVALIDA", "El tipo de contenido de la solicitud no es válido."),
        _ => ("SOLICITUD_INVALIDA", "La solicitud no es válida."),
    };
    await RespuestasDeError.EscribirAsync(response, response.StatusCode, codigo, mensaje);
});

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapControllers();

app.Run();

// Visible para WebApplicationFactory en los tests de integración.
public partial class Program;
