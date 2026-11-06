# incoherencias-abiertas.ps1  ·  SessionStart
# Al abrir sesion, recuerda las incoherencias sin resolver.
# Registro unico del repositorio (../../INCOHERENCIAS.md, CLAUDE.md raiz)
$archivo = Join-Path $env:CLAUDE_PROJECT_DIR '..\..\INCOHERENCIAS.md'
if (Test-Path $archivo) {
    $abiertas = (Select-String -Path $archivo -Pattern 'Estado:\*\*\s*ABIERTA' -AllMatches).Count
    if ($abiertas -gt 0) {
        @{
            hookSpecificOutput = @{
                hookEventName     = 'SessionStart'
                additionalContext = "ATENCION: hay $abiertas incoherencia(s) ABIERTA(s) en INCOHERENCIAS.md (raiz del repositorio). Leelas antes de escribir codigo que dependa de esos puntos. No las resuelvas por tu cuenta."
            }
        } | ConvertTo-Json -Depth 5
    }
}
exit 0
