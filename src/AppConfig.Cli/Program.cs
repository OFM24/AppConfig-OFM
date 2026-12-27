using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppConfig.Sdk;

const string Ayuda = """
    appconfig: lee la configuración de una aplicación.

      appconfig get <clave>                 Escribe un valor
      appconfig export [--format env|json]  Escribe todos los valores (env se puede cargar con: eval "$(appconfig export)")
      appconfig run -- <programa> [args]    Ejecuta un programa con los valores como variables de entorno

    Necesita las variables de entorno APPCONFIG_URL y APPCONFIG_KEY.
    En las variables, "Smtp:Host" se llama Smtp__Host, y los puntos y guiones pasan a "_".
    Los flags aparecen como FeatureFlags:<nombre>.
    """;

Console.OutputEncoding = new System.Text.UTF8Encoding(false); // Sin esto, Windows estropea las tildes al redirigir la salida.

if (args is [] or ["-h" or "--help" or "help"])
{
    Console.WriteLine(Ayuda);
    return 0;
}

try
{
    switch (args)
    {
        case ["get", var clave]:
            if (!(await LeerAsync()).TryGetValue(clave, out var valor)) return Fallar($"La clave '{clave}' no existe.");
            Console.WriteLine(valor);
            return 0;
        case ["export"] or ["export", "--format", "env"]:
            foreach (var (nombre, v) in Variables(await LeerAsync())) Console.Write($"export {nombre}='{v.Replace("'", "'\\''")}'\n");
            return 0;
        case ["export", "--format", "json"]:
            Console.WriteLine(JsonSerializer.Serialize(await LeerAsync(), new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return 0;
        case ["run", "--", var programa, .. var argumentos]:
            return await EjecutarAsync(programa, argumentos);
        default:
            return Fallar("Orden no reconocida. Usa: appconfig --help");
    }
}
catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.ComponentModel.Win32Exception)
{
    return Fallar(ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized } ? "La API key no es válida, ha caducado o está revocada." : ex.Message);
}

static async Task<SortedDictionary<string, string?>> LeerAsync()
{
    if (!Uri.TryCreate(Environment.GetEnvironmentVariable("APPCONFIG_URL"), UriKind.Absolute, out var url)
        || Environment.GetEnvironmentVariable("APPCONFIG_KEY") is not { Length: > 0 } key)
        throw new InvalidOperationException("Define las variables de entorno APPCONFIG_URL y APPCONFIG_KEY.");
    using var cliente = new AppConfigCliente(url, key);
    var configuracion = (await cliente.ObtenerAsync())!;
    var todo = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    foreach (var (clave, valor) in configuracion.Valores) todo[clave] = valor;
    foreach (var (clave, activo) in configuracion.Flags) todo["FeatureFlags:" + clave] = activo ? "true" : "false";
    return todo;
}

static Dictionary<string, string> Variables(IEnumerable<KeyValuePair<string, string?>> valores)
{
    // En Windows las variables no distinguen mayúsculas: "a.b" y "A-B" también chocarían.
    var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var (clave, valor) in valores)
    {
        // Las claves de un objeto JSON son libres: se limpian para que nada se cuele en el eval del shell.
        var nombre = Regex.Replace(clave.Replace(":", "__"), "[^A-Za-z0-9_]", "_");
        if (nombre.Length == 0 || char.IsAsciiDigit(nombre[0])) nombre = "_" + nombre;
        if (!variables.TryAdd(nombre, valor ?? "")) throw new InvalidOperationException($"Dos claves dan la misma variable de entorno: {nombre}.");
    }
    return variables;
}

static async Task<int> EjecutarAsync(string programa, string[] argumentos)
{
    var inicio = new ProcessStartInfo(programa, argumentos) { UseShellExecute = false };
    foreach (var (nombre, valor) in Variables(await LeerAsync())) inicio.Environment[nombre] = valor;
    inicio.Environment.Remove("APPCONFIG_KEY"); // El programa recibe sus valores; la credencial no le hace falta.
    Console.CancelKeyPress += (_, e) => e.Cancel = true; // Ctrl+C lo recibe el programa, que decide cómo terminar.
    using var proceso = Process.Start(inicio)!;
    await proceso.WaitForExitAsync();
    return proceso.ExitCode;
}

static int Fallar(string mensaje)
{
    Console.Error.WriteLine("Error: " + mensaje);
    return 1;
}
