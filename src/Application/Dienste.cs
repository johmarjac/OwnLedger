using Microsoft.Extensions.DependencyInjection;

namespace OwnLedger.Application;

/// <summary>Anwendungsfälle und Schnittstellen.</summary>
public static class Dienste
{
    public static IServiceCollection AddApplication(this IServiceCollection dienste)
    {
        dienste.AddSingleton<Modulverwaltung>();
        return dienste;
    }
}
