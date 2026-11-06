using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contratos.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SagaCateringYFechasDeAuditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_contratos_catering_activo_por_paciente",
                table: "contratos");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "servicios_catalogo",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "servicios_catalogo",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "pacientes_conocidos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "pacientes_conocidos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "facturas",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "facturas",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "factura_lineas",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "factura_lineas",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "controles_adicionales",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "controles_adicionales",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AlterColumn<Guid>(
                name: "factura_id",
                table: "contratos",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<string>(
                name: "estado",
                table: "contratos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_creacion",
                table: "contratos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fecha_modificacion",
                table: "contratos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "contratos",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "ux_contratos_catering_activo_por_paciente",
                table: "contratos",
                column: "paciente_id",
                unique: true,
                filter: "servicio_tipo = 'CATERING' AND estado IN ('ACTIVO', 'PENDIENTE_CONFIRMACION')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_contratos_catering_activo_por_paciente",
                table: "contratos");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "servicios_catalogo");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "servicios_catalogo");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "pacientes_conocidos");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "pacientes_conocidos");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "facturas");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "factura_lineas");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "factura_lineas");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "controles_adicionales");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "controles_adicionales");

            migrationBuilder.DropColumn(
                name: "fecha_creacion",
                table: "contratos");

            migrationBuilder.DropColumn(
                name: "fecha_modificacion",
                table: "contratos");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "contratos");

            migrationBuilder.AlterColumn<Guid>(
                name: "factura_id",
                table: "contratos",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "estado",
                table: "contratos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30);

            migrationBuilder.CreateIndex(
                name: "ux_contratos_catering_activo_por_paciente",
                table: "contratos",
                column: "paciente_id",
                unique: true,
                filter: "servicio_tipo = 'CATERING' AND estado = 'ACTIVO'");
        }
    }
}
