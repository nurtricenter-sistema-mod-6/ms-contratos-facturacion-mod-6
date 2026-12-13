using System.Security.Claims;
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
using Contratos.WebApi.Salud;
using Contratos.WebApi.ServiceDiscovery;
using Joseco.DDD.Core.Abstractions;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    // DESIGN.md §9: enums como string en mayúsculas, propiedades en
    // camelCase. Sin el converter, un cuerpo como {"tipo":"CATERING"} se
    // rechaza con 400 antes de llegar al handler.
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// D7: el reloj del negocio es inyectable; los tests lo reemplazan por uno fijo.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<ContratosDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("ContratosDatabase")));

builder.Services.AddScoped<IContratoRepository, ContratoRepository>();
builder.Services.AddScoped<IFacturaRepository, FacturaRepository>();
builder.Services.AddScoped<IControlAdicionalRepository, ControlAdicionalRepository>();
builder.Services.AddScoped<IServicioCatalogoRepository, ServicioCatalogoRepository>();
builder.Services.AddScoped<IPacienteConocidoStore, PacienteConocidoStore>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// DESIGN.md §21: RabbitMQ con Transactional Outbox para publicar
// y un consumidor con inbox idempotente: los eventos entrantes llegan por el bus.
builder.Services.AddMensajeria(builder.Configuration);

// Los handlers inyectan FacturacionOptions directamente, no IOptions<T>: se
// liga la sección de configuración y además se expone la instancia resuelta.
builder.Services.Configure<FacturacionOptions>(
    builder.Configuration.GetSection(FacturacionOptions.SeccionConfiguracion));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<FacturacionOptions>>().Value);

// Plazo de la saga de catering y proceso programado (timeout y cierre diario).
builder.Services.Configure<SagaOptions>(builder.Configuration.GetSection(SagaOptions.SeccionConfiguracion));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<SagaOptions>>().Value);
builder.Services.Configure<TareasOptions>(builder.Configuration.GetSection(TareasOptions.SeccionConfiguracion));
builder.Services.AddHostedService<TareasProgramadasBackgroundService>();

// Doble escaneo: los command handlers viven en
// Contratos.Application, los cinco query handlers en Contratos.Infrastructure
// (DESIGN.md §10). Sin el segundo assembly, toda consulta responde
// "No handler registered".
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(
    typeof(ContratarServicioCommand).Assembly,
    typeof(ContratosDbContext).Assembly));

// Seguridad: el token lo emite el API Gateway (POST /auth/login) y
// aquí se vuelve a validar con el mismo secreto, issuer y audience, para que
// nadie se salte el Gateway llamando directo a este puerto. El rol viaja en el
// claim "rol".
var jwt = builder.Configuration.GetSection("Jwt");
var jwtSecret = jwt["Secret"]
    ?? throw new InvalidOperationException("Falta configurar Jwt:Secret (variable de entorno Jwt__Secret).");

// S6: las credenciales del broker salen del .env (RabbitMq__UserName / RabbitMq__Password), sin valor
// por defecto. Con RabbitMq:Habilitado=false (tests, sin broker) no se exigen.
if (builder.Configuration.GetValue("RabbitMq:Habilitado", true))
{
    foreach (var clave in new[] { "RabbitMq:UserName", "RabbitMq:Password" })
        if (string.IsNullOrWhiteSpace(builder.Configuration[clave]))
            throw new InvalidOperationException($"Falta configurar {clave} (variable de entorno {clave.Replace(":", "__")}).");
}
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
        // DESIGN.md §13.4 (D2, D2.1): 401 y 403 también responden {codigo, mensaje}
        // con el catálogo común.
        options.Events = new JwtBearerEvents
        {
            // S8: un token con más de un rol no tiene ninguno,
            // así todo endpoint con roles responde 403, igual que el gateway.
            OnTokenValidated = context =>
            {
                if (context.Principal?.Identity is ClaimsIdentity identidad)
                {
                    var roles = identidad.FindAll("rol").ToList();
                    if (roles.Count > 1)
                        roles.ForEach(identidad.RemoveClaim);
                }
                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await RespuestasDeError.EscribirAsync(context.Response, ErroresGenericos.NoAutenticado);
            },
            OnForbidden = context => RespuestasDeError.EscribirAsync(context.Response, ErroresGenericos.AccesoDenegado),
        };
    });

// DESIGN.md §13.4 (D2, D2.1): un cuerpo, query o valor de ruta que no se puede
// leer responde 400 {codigo, mensaje}, no un ProblemDetails. Un id de ruta o de
// query mal formado es ID_INVALIDO; un campo del cuerpo, SOLICITUD_INVALIDA.
// SuppressMapClientErrors: los 4xx sin cuerpo del framework (415) los escribe
// UseStatusCodePages con el catálogo común, no un ProblemDetails.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
{
    options.SuppressMapClientErrors = true;
    options.InvalidModelStateResponseFactory = context =>
    {
        var claves = context.ModelState.Where(e => e.Value?.Errors.Count > 0).Select(e => e.Key).ToList();
        var idMalFormado = claves.FirstOrDefault(clave => context.ActionDescriptor.Parameters
            .Any(p => p.Name == clave && (p.ParameterType == typeof(Guid) || p.ParameterType == typeof(Guid?))));
        if (idMalFormado is not null)
            return RespuestasDeError.ComoResultado(ErroresGenericos.IdInvalido(idMalFormado));

        // El lector JSON informa el campo como "$.campo"; se prefiere a la clave del parámetro.
        var campo = claves.FirstOrDefault(c => c.StartsWith("$.", StringComparison.Ordinal))?[2..]
            ?? claves.FirstOrDefault(c => c != "$" && !c.StartsWith('$'));
        return RespuestasDeError.ComoResultado(string.IsNullOrEmpty(campo)
            ? ErroresGenericos.SolicitudInvalida
            : ErroresGenericos.CampoInvalido(campo));
    };
});

// S8: todo endpoint exige autenticación salvo que se declare
// anónimo (solo /health).
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// Service Discovery: se registra en Consul con health check a GET /health.
// H2: la base y el broker, con el JSON común de RespuestaSalud.
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ContratosDbContext>(RespuestaSalud.BaseDeDatos)
    .AddCheck<RabbitMqHealthCheck>(RespuestaSalud.Broker, timeout: TimeSpan.FromSeconds(3));
builder.Services.RegisterServiceToServiceDiscovery(builder.Configuration);

var app = builder.Build();

// H3: el primero del pipeline (antes de Swagger y del middleware de errores), así el id de
// correlación cubre también las respuestas de error y los logs de toda la petición.
app.UseMiddleware<CorrelacionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// DESIGN.md §14: migraciones automáticas en Development, resolviendo el
// DbContext desde un scope antes del pipeline HTTP. En Docker se activan con
// Database:MigrarAlArrancar (el contenedor corre en Production).
if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Database:MigrarAlArrancar", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ContratosDbContext>().Database.Migrate();
}

// Traduce cualquier fallo de abajo a {codigo, mensaje} una sola vez (DESIGN.md §13, D2).
app.UseMiddleware<ExceptionHandlingMiddleware>();

// D2.1: los errores del framework sin cuerpo (path inexistente, método no
// permitido, tipo de contenido) también responden {codigo, mensaje} del catálogo.
app.UseStatusCodePages(context =>
{
    var response = context.HttpContext.Response;
    var error = ErroresGenericos.PorStatus(response.StatusCode);
    return RespuestasDeError.EscribirAsync(response, response.StatusCode, error.Codigo, error.Mensaje);
});

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = RespuestaSalud.EscribirAsync })
    .AllowAnonymous();
app.MapControllers();

app.Run();

// Visible para WebApplicationFactory en los tests de integración.
public partial class Program;
