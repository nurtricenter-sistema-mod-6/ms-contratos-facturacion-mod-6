namespace Contratos.Application.Tests.Fakes;

// S21: reloj inyectable con un instante fijo y modificable por el test.
public sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
{
    // 2026-03-10 12:00 en La Paz (UTC-4).
    public static readonly DateTimeOffset MediodiaLaPaz = new(2026, 3, 10, 12, 0, 0, TimeSpan.FromHours(-4));

    public DateTimeOffset Ahora { get; set; } = ahora;

    public RelojFijo() : this(MediodiaLaPaz) { }

    public override DateTimeOffset GetUtcNow() => Ahora.ToUniversalTime();
}
