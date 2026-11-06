using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Contratos.Infrastructure.Persistence;

// S23: fecha_creacion y fecha_modificacion de todo lo que se crea o se modifica.
// Se guardan como instante (timestamptz), las fija la capa de persistencia con
// el reloj inyectado (S21) y se devuelven en UTC-4 (ZonaNegocio.EnZona).
internal static class Auditoria
{
    public const string Creacion = "FechaCreacion";
    public const string Modificacion = "FechaModificacion";

    public static void Configurar<T>(EntityTypeBuilder<T> builder) where T : class
    {
        builder.Property<DateTimeOffset>(Creacion)
            .HasColumnName("fecha_creacion")
            .HasDefaultValueSql("now()")
            .IsRequired();
        builder.Property<DateTimeOffset>(Modificacion)
            .HasColumnName("fecha_modificacion")
            .HasDefaultValueSql("now()")
            .IsRequired();
    }

    public static void Aplicar(ChangeTracker changeTracker, TimeProvider reloj)
    {
        var ahora = reloj.GetUtcNow();
        var entradas = changeTracker.Entries().ToList();

        // Un cambio en un objeto de valor (owned) es un cambio de su dueño: por
        // ejemplo, RegistrarPago solo asigna Contrato.Pago.
        foreach (var owned in entradas.Where(e => e.Metadata.IsOwned()
                     && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var dueno = BuscarDueno(owned, entradas);
            if (dueno is { State: EntityState.Unchanged })
                dueno.Property(Modificacion).CurrentValue = ahora;
        }

        foreach (var entrada in entradas)
        {
            if (entrada.Metadata.FindProperty(Creacion) is null)
                continue;

            switch (entrada.State)
            {
                case EntityState.Added:
                    entrada.Property(Creacion).CurrentValue = ahora;
                    entrada.Property(Modificacion).CurrentValue = ahora;
                    break;
                case EntityState.Modified:
                    entrada.Property(Creacion).IsModified = false;
                    entrada.Property(Modificacion).CurrentValue = ahora;
                    break;
            }
        }
    }

    // Sube por la cadena de ownership (Contrato -> Pago -> Monto) hasta la
    // primera entidad auditada, comparando la clave del owned con la del dueño.
    private static EntityEntry? BuscarDueno(EntityEntry owned, IReadOnlyList<EntityEntry> entradas)
    {
        var actual = owned;
        while (actual.Metadata.FindOwnership() is { } ownership)
        {
            var clave = ownership.Properties.Select(p => actual.Property(p.Name).CurrentValue).ToArray();
            var dueno = entradas.FirstOrDefault(e => e.Metadata == ownership.PrincipalEntityType
                && ownership.PrincipalKey.Properties.Select(p => e.Property(p.Name).CurrentValue).SequenceEqual(clave));
            if (dueno is null)
                return null;
            if (dueno.Metadata.FindProperty(Modificacion) is not null)
                return dueno;
            actual = dueno;
        }

        return null;
    }
}
