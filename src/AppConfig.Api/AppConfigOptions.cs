using System.ComponentModel.DataAnnotations;

namespace AppConfig.Api;

public class AppConfigOptions
{
    /// <summary>32 bytes en base64. Cifra los secretos: nunca se guarda en la base de datos.</summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Falta AppConfig:ClaveMaestra (32 bytes en base64).")]
    public string ClaveMaestra { get; set; } = "";

    /// <summary>Claves retiradas, para seguir leyendo lo que cifraron.</summary>
    public List<string> ClavesAnteriores { get; set; } = [];
    public bool AplicarMigraciones { get; set; } = true;

    [Range(1, 1_000_000)]
    public int LoginsPorMinuto { get; set; } = 10;

    /// <summary>Acceso al panel con OpenID Connect. Sin esta sección, solo hay cuentas propias.</summary>
    public SsoOptions? Sso { get; set; }

    /// <summary>IP o redes (CIDR) de los proxies inversos cuyas cabeceras X-Forwarded-* se aceptan.</summary>
    public List<string> Proxies { get; set; } = [];
}

public class SsoOptions
{
    /// <summary>URL del proveedor, la misma que anuncia como emisor.</summary>
    public string Autoridad { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    /// <summary>Crear una cuenta, sin permisos, a quien entre por primera vez. Con false, cada persona debe vincular antes la suya.</summary>
    public bool CrearCuentas { get; set; } = true;

    public bool Completa => Uri.TryCreate(Autoridad, UriKind.Absolute, out _) && ClientId.Length > 0 && ClientSecret.Length > 0;
}
