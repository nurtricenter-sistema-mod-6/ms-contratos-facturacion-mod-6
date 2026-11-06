using Contratos.Application.Configuration;
using Contratos.Application.Tests.Fakes;

namespace Contratos.Application.Tests.Configuration;

// S21: el "hoy" del negocio es el de America/La_Paz (UTC-4, sin horario de verano).
[Trait("Capa", "Unit")]
public class ZonaNegocioTests
{
    [Fact]
    public void Hoy_A_Las0330Utc_EsElDiaAnteriorEnLaPaz()
    {
        var reloj = new RelojFijo(new DateTimeOffset(2026, 3, 11, 3, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 3, 10), ZonaNegocio.Hoy(reloj));
    }

    [Fact]
    public void Ahora_DevuelveElInstanteConDesplazamientoMenosCuatro()
    {
        var reloj = new RelojFijo(new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.Zero));

        var ahora = ZonaNegocio.Ahora(reloj);

        Assert.Equal(TimeSpan.FromHours(-4), ahora.Offset);
        Assert.Equal(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(-4)), ahora);
    }
}
