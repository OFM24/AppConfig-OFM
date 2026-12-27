namespace AppConfig.Domain;

/// <summary>Un dato incumple una regla del dominio. El mensaje se puede mostrar al usuario.</summary>
public class DominioException(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

/// <summary>No existe, o quien pregunta no puede saber que existe.</summary>
public sealed class NoEncontradoException(string mensaje) : DominioException(mensaje);

public sealed class AccesoDenegadoException(string mensaje) : DominioException(mensaje);

/// <summary>Otro cambio se ha adelantado o el elemento ya existe.</summary>
public sealed class ConflictoException(string mensaje, Exception? causa = null) : DominioException(mensaje, causa);
