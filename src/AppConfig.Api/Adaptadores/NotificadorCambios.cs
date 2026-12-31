using System.Collections.Concurrent;
using AppConfig.Application.Puertos;

namespace AppConfig.Api.Adaptadores;

/// <summary>Avisos dentro de esta instancia. Las demás se enteran por el sondeo de <see cref="Endpoints.ConsumoEndpoints"/>.</summary>
public class NotificadorCambios : INotificadorCambios
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _esperas = new();

    public void Avisar(Guid proyectoId)
    {
        if (_esperas.TryRemove(proyectoId, out var espera))
            espera.SetResult();
    }

    public Task EsperarAsync(Guid proyectoId) =>
        _esperas.GetOrAdd(proyectoId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
}
