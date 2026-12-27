using System.Text.Json;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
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
    public DbSet<RegistroAuditoria> Auditoria => Set<RegistroAuditoria>();

    public async Task GuardarAsync(CancellationToken ct = default)
    {
        try { await SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException ex) { throw new ConflictoException("Otra persona ha hecho un cambio a la vez. Recarga y vuelve a intentarlo.", ex); }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry })
        {
            throw new ConflictoException("Ya existe, o se acaba de crear a la vez. Recarga y vuelve a intentarlo.", ex);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) => builder.Properties<DateTime>().HaveConversion<UtcConverter>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.Id).ValueGeneratedNever();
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
            ComoJson(e.Property(x => x.Entradas));
            e.HasOne<Entorno>().WithOne().HasForeignKey<Configuracion>(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<VersionConfiguracion>(e =>
        {
            e.ToTable("versiones");
            e.HasKey(x => new { x.EntornoId, x.Numero });
            e.Property(x => x.Numero).ValueGeneratedNever();
            ComoJson(e.Property(x => x.Entradas));
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ApiKey>(e =>
        {
            e.ToTable("api_keys");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Entorno>().WithMany().HasForeignKey(x => x.EntornoId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RegistroAuditoria>().ToTable("auditoria");
    }

    private static void ComoJson(PropertyBuilder<IReadOnlyList<Entrada>> propiedad) => propiedad.HasColumnType("longtext").HasConversion(
        new ValueConverter<IReadOnlyList<Entrada>, string>(v => Escribir(v), v => Leer(v)),
        new ValueComparer<IReadOnlyList<Entrada>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v)); // Las listas no se modifican: no hace falta copiarlas.

    private static string Escribir(IReadOnlyList<Entrada> entradas) => JsonSerializer.Serialize(entradas.Select(e => new EntradaGuardada(e.Clave, e.Tipo, e.Valor)));
    private static IReadOnlyList<Entrada> Leer(string json) =>
        JsonSerializer.Deserialize<List<EntradaGuardada>>(json)!.Select(e => Entrada.Restaurar(e.Clave, e.Tipo, e.Valor)).ToList();

    /// <summary>Formato en la base de datos, independiente del dominio.</summary>
    private sealed record EntradaGuardada(string Clave, TipoEntrada Tipo, string Valor);

    /// <summary>MySQL no guarda la zona horaria: se escribe en UTC y se marca como UTC al leer.</summary>
    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
