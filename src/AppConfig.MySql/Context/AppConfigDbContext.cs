using AppConfig.Domain;
using AppConfig.Domain.Puertos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MySqlConnector;

namespace AppConfig.MySql.Context;

/// <summary>El esquema lo crean los scripts de Migrations/Scripts, no las migraciones de EF.</summary>
public class AppConfigDbContext(DbContextOptions<AppConfigDbContext> options) : DbContext(options), IUnidadTrabajo
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Sesion> Sesiones => Set<Sesion>();
    public DbSet<Proyecto> Proyectos => Set<Proyecto>();
    public DbSet<Configuracion> Configuraciones => Set<Configuracion>();
    public DbSet<VersionConfiguracion> Versiones => Set<VersionConfiguracion>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ReglasProyecto> Reglas => Set<ReglasProyecto>();
    public DbSet<Propuesta> Propuestas => Set<Propuesta>();
    public DbSet<IntentosAcceso> Intentos => Set<IntentosAcceso>();
    public DbSet<Dispositivo> Dispositivos => Set<Dispositivo>();
    public DbSet<Lectura> Lecturas => Set<Lectura>();
    public DbSet<RegistroAuditoria> Auditoria => Set<RegistroAuditoria>();

    private readonly List<Func<CancellationToken, Task>> _alGuardar = [];

    /// <summary>Deja una orden directa, como borrar sin leer antes las filas, para la transacción del próximo guardado.</summary>
    internal void AlGuardar(Func<CancellationToken, Task> orden) => _alGuardar.Add(orden);

    public void Olvidar()
    {
        ChangeTracker.Clear();
        _alGuardar.Clear();
    }

    public async Task GuardarAsync(CancellationToken ct = default)
    {
        try
        {
            if (Database.CurrentTransaction is not null)
                await EscribirAsync(ct); // La confirma EnExclusivaAsync.
            else if (_alGuardar.Count == 0)
                await SaveChangesAsync(ct);
            else
                await EnTransaccionAsync(() => EscribirAsync(ct), ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictoException("Otra persona ha hecho un cambio a la vez. Recarga y vuelve a intentarlo.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry })
        {
            throw new ConflictoException("Ya existe, o se acaba de crear a la vez. Recarga y vuelve a intentarlo.", ex);
        }
    }

    public Task EnExclusivaAsync(Cerrojo cerrojo, Func<Task> accion, CancellationToken ct = default) =>
        EnTransaccionAsync(
            async () =>
            {
                // Es lo primero de la transacción: lo que se lea después ya incluye lo que guardó quien tenía el cerrojo.
                // Siempre en el mismo orden, para que dos cerrojos no se esperen el uno al otro.
                if (cerrojo.TodosLosUsuarios)
                    await Database.ExecuteSqlAsync($"SELECT Id FROM usuarios ORDER BY Id FOR UPDATE", ct);
                if (cerrojo.UsuarioId is { } usuario)
                    await Database.ExecuteSqlAsync($"SELECT Id FROM usuarios WHERE Id = {usuario} FOR UPDATE", ct);
                if (cerrojo.ProyectoId is { } proyecto)
                    await Database.ExecuteSqlAsync($"SELECT Id FROM proyectos WHERE Id = {proyecto} FOR UPDATE", ct);
                await accion();
            },
            ct
        );

    /// <summary>Los cambios siguen pendientes hasta confirmar: si se corta la conexión, se repite la transacción entera.</summary>
    private async Task EnTransaccionAsync(Func<Task> accion, CancellationToken ct)
    {
        await Database
            .CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using var transaccion = await Database.BeginTransactionAsync(ct);
                await accion();
                await transaccion.CommitAsync(ct);
            });
        ChangeTracker.AcceptAllChanges();
        _alGuardar.Clear();
    }

    private async Task EscribirAsync(CancellationToken ct)
    {
        await SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
        foreach (var orden in _alGuardar)
            await orden(ct);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.Id).ValueGeneratedNever();
            // Un código del segundo factor no puede servir dos veces, ni siquiera a la vez.
            e.Property(x => x.TotpUltimoPaso).IsConcurrencyToken();
            e.Property(x => x.Recuperacion).IsConcurrencyToken();
            e.HasMany(x => x.Permisos).WithOne().HasForeignKey(p => p.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Permisos).AutoInclude();
        });
        model.Entity<Permiso>(e =>
        {
            e.ToTable("permisos");
            e.HasKey(x => new { x.UsuarioId, x.EntornoId });
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Sesion>(e =>
        {
            e.ToTable("sesiones");
            e.HasKey(x => x.Hash);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Proyecto>(e =>
        {
            e.ToTable("proyectos");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Ignore(x => x.Base);
            e.HasMany(x => x.Entornos).WithOne().HasForeignKey(x => x.ProyectoId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Entornos).AutoInclude();
        });
        model.Entity<Entorno>(e =>
        {
            e.ToTable("entornos");
            e.Property(x => x.Id).ValueGeneratedNever();
        });
        model.Entity<Configuracion>(e =>
        {
            e.ToTable("configuraciones");
            e.HasKey(x => x.EntornoId);
            e.Property(x => x.EntornoId).ValueGeneratedNever();
            e.Property(x => x.Version).IsConcurrencyToken(); // Dos publicaciones simultáneas: solo gana una.
            e.Property(x => x.Entradas).ComoJson();
            e.HasOne<Entorno>().WithOne().HasForeignKey<Configuracion>(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<VersionConfiguracion>(e =>
        {
            e.ToTable("versiones");
            e.HasKey(x => new { x.EntornoId, x.Numero });
            e.Property(x => x.Numero).ValueGeneratedNever();
            e.Property(x => x.Entradas).ComoJson();
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ApiKey>(e =>
        {
            e.ToTable("api_keys");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ReglasProyecto>(e =>
        {
            e.ToTable("reglas");
            e.HasKey(x => x.ProyectoId);
            e.Property(x => x.ProyectoId).ValueGeneratedNever();
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.Reglas).ComoJson();
            e.HasOne<Proyecto>().WithOne().HasForeignKey<ReglasProyecto>(x => x.ProyectoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Propuesta>(e =>
        {
            e.ToTable("propuestas");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Estado).IsConcurrencyToken(); // Dos personas la revisan a la vez: solo cuenta una.
            e.Property(x => x.Cambios).ComoJson();
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<IntentosAcceso>(e =>
        {
            e.ToTable("intentos_acceso");
            e.HasKey(x => new { x.UsuarioId, x.Origen });
            e.Property(x => x.Fallos).IsConcurrencyToken();
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Dispositivo>(e =>
        {
            e.ToTable("dispositivos");
            e.HasKey(x => x.Hash);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Lectura>(e =>
        {
            e.ToTable("lecturas");
            e.HasKey(x => new
            {
                x.ApiKeyId,
                x.VersionBase,
                x.Version,
                x.Ip,
            });
        });
        model.Entity<RegistroAuditoria>().ToTable("auditoria");
    }

    /// <summary>MySQL no guarda la zona horaria: se escribe en UTC y se marca como UTC al leer.</summary>
    private sealed class UtcConverter()
        : ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc)
        );
}
