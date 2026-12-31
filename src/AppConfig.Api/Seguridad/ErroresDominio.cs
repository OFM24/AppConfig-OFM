using AppConfig.Domain;

namespace AppConfig.Api.Seguridad;

/// <summary>Traduce las excepciones del dominio a respuestas HTTP. Las demás acaban en el log y en un 500 sin detalles.</summary>
public class ErroresDominio(RequestDelegate siguiente)
{
    public async Task InvokeAsync(HttpContext http)
    {
        try
        {
            await siguiente(http);
        }
        catch (DominioException error) when (!http.Response.HasStarted)
        {
            await Results
                .Problem(
                    error.Message,
                    statusCode: error switch
                    {
                        NoEncontradoException => StatusCodes.Status404NotFound,
                        AccesoDenegadoException => StatusCodes.Status403Forbidden,
                        ConflictoException => StatusCodes.Status409Conflict,
                        _ => StatusCodes.Status400BadRequest,
                    }
                )
                .ExecuteAsync(http);
        }
    }
}
