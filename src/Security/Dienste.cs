using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Security;

/// <summary>Schlüsselverwaltung und Verschlüsselung.</summary>
public static class Dienste
{
    public static IServiceCollection AddSecurity(this IServiceCollection dienste, Argon2Aufwand? aufwand = null)
    {
        dienste.AddSingleton<ISchluesselverwaltung>(new Schluesselverwaltung(aufwand ?? Argon2Aufwand.Standard));
        dienste.AddSingleton<IVerschluesselung, Verschluesselung>();
        return dienste;
    }
}
