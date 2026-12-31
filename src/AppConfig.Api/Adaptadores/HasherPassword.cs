using AppConfig.Application.Puertos;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AppConfig.Api.Adaptadores;

/// <summary>PBKDF2-SHA512 con sal, con el formato de ASP.NET Core Identity.</summary>
public class HasherPassword : IHasherPassword
{
    private static readonly object SinUsuario = new();
    private readonly PasswordHasher<object> _hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = 210_000 }));

    public string Hash(string password) => _hasher.HashPassword(SinUsuario, password);

    public bool Verificar(string hash, string? password) =>
        _hasher.VerifyHashedPassword(SinUsuario, hash, password ?? "") != PasswordVerificationResult.Failed;
}
