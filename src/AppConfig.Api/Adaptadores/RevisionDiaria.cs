using AppConfig.Application;

namespace AppConfig.Api.Adaptadores;

/// <summary>Al arrancar y cada día: limpia lo caducado y avisa en el log de las API keys que van a caducar.</summary>
public class RevisionDiaria(IServiceScopeFactory ambitos, ILogger<RevisionDiaria> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken fin)
    {
        using var reloj = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await using var ambito = ambitos.CreateAsyncScope();
                foreach (var key in await ambito.ServiceProvider.GetRequiredService<Avisos>().RevisionDiariaAsync(fin))
                    log.LogWarning(
                        "La API key '{Nombre}' de {Proyecto}/{Entorno} caduca el {Expira:yyyy-MM-dd}.",
                        key.Nombre,
                        key.Proyecto,
                        key.Entorno,
                        key.Expira
                    );
            }
            catch (Exception ex) when (!fin.IsCancellationRequested)
            {
                log.LogError(ex, "Ha fallado la revisión diaria. Se repetirá mañana.");
            }
            catch (OperationCanceledException)
            {
                return;
            }
        } while (
            await reloj.WaitForNextTickAsync(fin).AsTask().ContinueWith(t => t.IsCompletedSuccessfully && t.Result, TaskScheduler.Default)
        );
    }
}
