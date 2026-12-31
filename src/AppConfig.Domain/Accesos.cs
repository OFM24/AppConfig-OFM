namespace AppConfig.Domain;

/// <summary>
/// Fallos de acceso a una cuenta desde un origen. Se cuentan por separado para que quien falle a propósito se bloquee a sí mismo y no al dueño:
/// cada IP y cada navegador conocido tienen su cuenta, y hay otra para el conjunto de los navegadores desconocidos.
/// </summary>
public class IntentosAcceso
{
    public static readonly TimeSpan Duracion = TimeSpan.FromMinutes(15);

    /// <summary>Límite de una IP, de un navegador conocido o del segundo factor.</summary>
    public const int Maximo = 5;

    /// <summary>Límite de todos los navegadores desconocidos juntos, contra ataques repartidos entre muchas IP.</summary>
    public const int MaximoConjunto = 50;
    public const string Conjunto = "*";
    public const string SegundoFactor = "2fa";

    private IntentosAcceso() { }

    public IntentosAcceso(Guid usuarioId, string origen) => (UsuarioId, Origen) = (usuarioId, origen);

    public Guid UsuarioId { get; private set; }
    public string Origen { get; private set; } = null!;
    public int Fallos { get; private set; }

    /// <summary>Al pasar, los fallos dejan de contar.</summary>
    public DateTime Caduca { get; private set; }

    public bool Bloqueado(DateTime ahoraUtc) => ahoraUtc < Caduca && Fallos >= (Origen == Conjunto ? MaximoConjunto : Maximo);

    /// <summary>Devuelve true si este fallo es el que lo bloquea.</summary>
    public bool Fallar(DateTime ahoraUtc)
    {
        var antes = Bloqueado(ahoraUtc);
        (Fallos, Caduca) = (ahoraUtc < Caduca ? Fallos + 1 : 1, ahoraUtc + Duracion);
        return !antes && Bloqueado(ahoraUtc);
    }
}

/// <summary>Navegador desde el que alguien ya entró en su cuenta. Se guarda solo el hash del valor de su cookie.</summary>
public class Dispositivo
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromDays(180);

    private Dispositivo() { }

    public static (Dispositivo Dispositivo, string Valor) Recordar(Guid usuarioId, DateTime ahoraUtc)
    {
        var valor = Credenciales.Generar("");
        return (
            new Dispositivo
            {
                Hash = Credenciales.Hash(valor),
                UsuarioId = usuarioId,
                Expira = ahoraUtc + Vigencia,
            },
            valor
        );
    }

    public string Hash { get; private set; } = null!;
    public Guid UsuarioId { get; private set; }
    public DateTime Expira { get; private set; }
}

/// <summary>Entregas de una misma configuración a una API key desde una IP.</summary>
public class Lectura
{
    private Lectura() { }

    public Lectura(ApiKey key, string ambito, int versionBase, int version, string? ip, DateTime ahoraUtc)
    {
        (ApiKeyId, Nombre) = (key.Id, key.Nombre);
        (Ambito, VersionBase, Version) = (ambito, versionBase, version);
        Ip = ip ?? "";
        (Primera, Ultima, Veces) = (ahoraUtc, ahoraUtc, 1);
    }

    public Guid ApiKeyId { get; private set; }
    public string Nombre { get; private set; } = null!;
    public string Ambito { get; private set; } = null!;
    public int VersionBase { get; private set; }
    public int Version { get; private set; }
    public string Ip { get; private set; } = null!;
    public DateTime Primera { get; private set; }
    public DateTime Ultima { get; private set; }
    public int Veces { get; private set; }
}
