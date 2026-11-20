using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Contratos.Infrastructure.Persistence;

// Solo para herramientas de diseño (dotnet ef migrations add/database update):
// usa la cadena de conexión de desarrollo local (DESIGN.md §14).
public sealed class ContratosDbContextFactory : IDesignTimeDbContextFactory<ContratosDbContext>
{
    public ContratosDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ContratosDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Port=5432;Database=contratos_db;Username=postgres;Password=postgres");

        return new ContratosDbContext(optionsBuilder.Options);
    }
}
