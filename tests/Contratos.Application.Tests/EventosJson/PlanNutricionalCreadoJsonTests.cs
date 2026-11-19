using System.Text.Json;
using Contratos.Application.IntegrationEvents.Entrantes;

namespace Contratos.Application.Tests.EventosJson;

public class PlanNutricionalCreadoJsonTests
{
    // Event catalog (ESTADO-IMPLEMENTACION.md §5), plan_nutricional.creado, consumed (K4, INC-11):
    // plan_id, paciente_id, fecha_inicio, fecha_fin, duracion_dias, estado, plantilla_origen_id,
    // necesidad{...} in snake_case. BC3 only needs fecha_inicio and duracion_dias (RN-01b); the
    // rest of the payload must be tolerated, not rejected.
    [Fact]
    public void Deserializa_el_payload_completo_de_plan_nutricional_en_snake_case()
    {
        // Arrange
        var planId = Guid.Parse("6f1c2a3b-4d5e-4f60-8a71-92b3c4d5e6f7");
        var pacienteId = Guid.Parse("1a2b3c4d-5e6f-4a70-8b91-a2b3c4d5e6f8");
        var json = $$"""
        {
          "plan_id": "{{planId}}",
          "paciente_id": "{{pacienteId}}",
          "fecha_inicio": "2026-09-07",
          "fecha_fin": "2026-09-21",
          "duracion_dias": 15,
          "estado": "ACTIVO",
          "plantilla_origen_id": null,
          "necesidad": {
            "calorias": "2000.00",
            "proteinas": "120.00",
            "grasas": "60.00",
            "carbohidratos": "250.00"
          }
        }
        """;

        // Act
        var evento = JsonSerializer.Deserialize<PlanNutricionalCreadoIntegrationEvent>(json, JsonTestOptions.SnakeCase);

        // Assert
        Assert.NotNull(evento);
        Assert.Equal(planId, evento!.PlanId);
        Assert.Equal(pacienteId, evento.PacienteId);
        Assert.Equal(new DateOnly(2026, 9, 7), evento.FechaInicio);
        Assert.Equal(15, evento.DuracionDias);
    }
}
