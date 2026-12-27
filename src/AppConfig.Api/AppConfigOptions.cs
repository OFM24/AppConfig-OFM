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

    /// <summary>IP o redes (CIDR) de los proxies inversos cuyas cabeceras X-Forwarded-* se aceptan.</summary>
    public List<string> Proxies { get; set; } = [];
}
