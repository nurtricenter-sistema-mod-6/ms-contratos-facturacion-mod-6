namespace Contratos.Application.Configuration;

// S21: el "hoy" del negocio se calcula en America/La_Paz con un reloj
// inyectable (TimeProvider), nunca con DateTime.Now ni DateTime.UtcNow.
// S23: las fechas de auditoría se devuelven en esta misma zona (UTC-4).
public static class ZonaNegocio
{
    public const string IdZona = "America/La_Paz";

    // Bolivia no tiene horario de verano: si el sistema no trae la base IANA,
    // el desplazamiento fijo de -4 h es exacto.
    private static readonly TimeZoneInfo Zona = Resolver();

    public static DateTimeOffset Ahora(TimeProvider reloj) => EnZona(reloj.GetUtcNow());

    public static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(Ahora(reloj).DateTime);

    public static DateTimeOffset EnZona(DateTimeOffset instante) => TimeZoneInfo.ConvertTime(instante, Zona);

    private static TimeZoneInfo Resolver()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(IdZona);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(IdZona, TimeSpan.FromHours(-4), IdZona, IdZona);
        }
    }
}
