using Joseco.DDD.Core.Results;

namespace Contratos.Domain.Shared;

public static class TypedIdValidator
{
    // C22: ningún identificador tipado admite Guid.Empty. S27 (REGLAS-MINIMAS D2.1):
    // es el caso genérico ID_INVALIDO, con el nombre del campo en camelCase.
    public static void ValidarNoVacio(Guid id, string campo)
    {
        if (id == Guid.Empty)
            throw new DomainException(new Error(
                "ID_INVALIDO",
                $"El identificador '{campo}' no tiene un formato válido.",
                ErrorType.Validation));
    }
}
