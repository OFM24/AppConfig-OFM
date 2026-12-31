using AppConfig.Domain.Puertos;

namespace AppConfig.Api.Adaptadores;

public class OrigenPeticion(IHttpContextAccessor http) : IOrigenPeticion
{
    public string? Ip =>
        http.HttpContext?.Connection.RemoteIpAddress is { } ip
            ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString().Split('%')[0]
            : null;
}
