# guardian-capas.ps1 - PreToolUse (Edit|Write)
# Blocks infrastructure dependencies inside the Domain layer.
# A1 (CLAUDE.md, reglas comunes): Domain only references Joseco.DDD.Core.
$ErrorActionPreference = 'Stop'
$payload = [Console]::In.ReadToEnd() | ConvertFrom-Json

$ruta = $payload.tool_input.file_path
if (-not $ruta) { exit 0 }

# Only C# files of the Domain layer
if ($ruta -notmatch '\.Domain[\\/]') { exit 0 }
if ($ruta -notmatch '\.cs$')         { exit 0 }

# Write sends 'content'; Edit sends 'new_string'
$contenido = $payload.tool_input.content
if (-not $contenido) { $contenido = $payload.tool_input.new_string }
if (-not $contenido) { exit 0 }

$prohibidos = @(
    'using\s+Microsoft\.EntityFrameworkCore',
    'using\s+Microsoft\.AspNetCore',
    'using\s+Npgsql',
    'using\s+System\.Text\.Json',
    'using\s+MediatR\s*;'          # MediatR.Contracts through DomainEvent is allowed
)

foreach ($p in $prohibidos) {
    if ($contenido -match $p) {
        $ns = ($contenido | Select-String -Pattern $p).Matches[0].Value
        @{
            hookSpecificOutput = @{
                hookEventName            = 'PreToolUse'
                permissionDecision       = 'deny'
                permissionDecisionReason = "Regla de dependencias (A1, CLAUDE.md): la capa Domain no puede referenciar infraestructura. Se intento escribir '$ns' en $ruta. Si de verdad hace falta, es una incoherencia: registrala con /incoherencia (INCOHERENCIAS.md en la raiz de este repositorio) y para."
            }
        } | ConvertTo-Json -Depth 5
        exit 0
    }
}

# DateTime.Now in Domain: warn, do not block (D7, DESIGN.md 9.3)
if ($contenido -match 'DateTime\.Now') {
    @{ systemMessage = "Aviso: DateTime.Now en la capa Domain. D7 y DESIGN.md 9.3: el dominio no usa DateTime.Now ni UtcNow; recibe la fecha por parametro." } | ConvertTo-Json
}
exit 0
