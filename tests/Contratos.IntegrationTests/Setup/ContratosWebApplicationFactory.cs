using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Contratos.Application.Ports;
using Contratos.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;

namespace Contratos.IntegrationTests.Setup;

// PostgreSQL real (Testcontainers), sin broker, sin Consul y sin el job
// programado: los tests disparan el ciclo del job a mano con el reloj fijo.
public sealed class ContratosWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Secreto que solo existe en los tests (S6): appsettings.json no trae ninguno y la fábrica lo inyecta.</summary>
    public const string SecretoJwt = "secreto-de-pruebas-de-integracion-de-al-menos-32-bytes";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16").Build();

    // D7: reloj fijo y modificable, compartido por la app y los tests.
    public RelojFijo Reloj { get; } = new();

    public CapturingIntegrationEventPublisher Publisher =>
        Services.GetRequiredService<CapturingIntegrationEventPublisher>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Jwt:Secret", SecretoJwt);
        builder.UseSetting("RabbitMq:Habilitado", "false");
        builder.UseSetting("Tareas:Habilitado", "false");
        builder.UseSetting("ServiceDiscovery:ServiceId", "");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ContratosDbContext>>();
            services.AddDbContext<ContratosDbContext>(options => options.UseNpgsql(_postgres.GetConnectionString()));

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Reloj);

            services.RemoveAll<IIntegrationEventPublisher>();
            services.AddSingleton<CapturingIntegrationEventPublisher>();
            services.AddSingleton<IIntegrationEventPublisher>(sp => sp.GetRequiredService<CapturingIntegrationEventPublisher>());
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Token("admin"));
    }

    // JWT firmado igual que los del API Gateway (el secreto lo inyecta esta fábrica como Jwt:Secret).
    // pacienteId agrega el claim paciente_id que emite el Gateway para el rol paciente (S4).
    public static string Token(string rol, Guid? pacienteId = null)
    {
        var credenciales = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SecretoJwt)),
            SecurityAlgorithms.HmacSha256);

        List<Claim> claims = [new Claim(JwtRegisteredClaimNames.Sub, "tests"), new Claim("rol", rol)];
        if (pacienteId is not null)
            claims.Add(new Claim("paciente_id", pacienteId.Value.ToString()));

        var token = new JwtSecurityToken(
            issuer: "nurtricenter-gateway",
            audience: "nurtricenter-api",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credenciales);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ContratosDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync() => await _postgres.DisposeAsync();
}

public sealed class RelojFijo : TimeProvider
{
    public DateTimeOffset Ahora { get; set; } = new(2026, 3, 10, 12, 0, 0, TimeSpan.FromHours(-4));

    public override DateTimeOffset GetUtcNow() => Ahora.ToUniversalTime();
}

public sealed class CapturingIntegrationEventPublisher : IIntegrationEventPublisher
{
    private readonly List<object> _eventos = [];

    public IReadOnlyList<TEvent> Eventos<TEvent>()
    {
        lock (_eventos)
            return _eventos.OfType<TEvent>().ToList();
    }

    public Task PublishAsync<TEvent>(TEvent evento, CancellationToken ct = default) where TEvent : class
    {
        lock (_eventos)
            _eventos.Add(evento);
        return Task.CompletedTask;
    }
}
