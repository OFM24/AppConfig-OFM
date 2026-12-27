using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public class ConsultarAuditoria(Acceso acceso, IAuditoriaRepository auditoria)
{
    public const int Pagina = 100;

    public async Task<IReadOnlyList<RegistroAuditoria>> ListarAsync(Guid actor, long? anterioresA, CancellationToken ct = default)
    {
        await acceso.AdministradorAsync(actor, ct);
        return await auditoria.ListarAsync(anterioresA, Pagina, ct);
    }
}
