namespace AppConfig.Domain;

/// <summary>Aplicación cuya configuración se gestiona. Agregado raíz de sus entornos.</summary>
public class Proyecto
{
    public const int NombreMaximo = 100;
    public const int EntornosMaximo = 20;
    private static readonly string[] EntornosIniciales = ["dev", "staging", "prod"];
    private readonly List<Entorno> _entornos = [];

    private Proyecto() { }

    /// <summary>Crea el proyecto con su entorno base y los habituales.</summary>
    public Proyecto(string clave, string nombre, DateTime ahoraUtc)
    {
        Clave = Textos.Slug(clave, "Clave del proyecto");
        Nombre = Textos.Obligatorio(nombre, NombreMaximo, "Nombre del proyecto");
        FechaCreado = ahoraUtc;
        _entornos.Add(new Entorno(Id, Entorno.NombreBase, 0));
        foreach (var entorno in EntornosIniciales)
            AgregarEntorno(entorno);
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Identifica al proyecto en las URL. No cambia.</summary>
    public string Clave { get; private set; } = null!;
    public string Nombre { get; private set; } = null!;
    public DateTime FechaCreado { get; private set; }
    public IReadOnlyList<Entorno> Entornos => _entornos;

    /// <summary>De él heredan todos los demás.</summary>
    public Entorno Base => _entornos.Single(e => e.EsBase);

    public Entorno AgregarEntorno(string nombre)
    {
        nombre = Textos.Slug(nombre, "Nombre del entorno");
        if (_entornos.Any(e => e.Nombre == nombre))
            throw new ConflictoException($"El entorno '{nombre}' ya existe.");
        if (_entornos.Count >= EntornosMaximo)
            throw new DominioException($"Un proyecto admite {EntornosMaximo} entornos como máximo.");
        var entorno = new Entorno(Id, nombre, _entornos.Max(e => e.Orden) + 1);
        _entornos.Add(entorno);
        return entorno;
    }

    /// <summary>
    /// Decide si los cambios de un entorno necesitan el visto bueno de otra persona. Proteger uno protege también la base:
    /// si no, bastaría con cambiarla a ella.
    /// </summary>
    public void Proteger(Entorno entorno, bool proteger)
    {
        if (!proteger && entorno.EsBase && _entornos.Any(e => e.Protegido && !e.EsBase))
            throw new DominioException("La base debe seguir protegida mientras lo esté otro entorno.");
        entorno.Proteger(proteger);
        if (proteger)
            Base.Proteger(true);
    }

    public Entorno? BuscarEntorno(string nombre) => _entornos.SingleOrDefault(e => e.Nombre == nombre.ToLowerInvariant());
}

public class Entorno
{
    public const string NombreBase = "base";

    private Entorno() { }

    internal Entorno(Guid proyectoId, string nombre, int orden) => (ProyectoId, Nombre, Orden) = (proyectoId, nombre, orden);

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ProyectoId { get; private set; }
    public string Nombre { get; private set; } = null!;
    public int Orden { get; private set; }

    /// <summary>Sus cambios los aprueba otra persona.</summary>
    public bool Protegido { get; private set; }

    internal void Proteger(bool valor) => Protegido = valor;

    public bool EsBase => Nombre == NombreBase;
}
