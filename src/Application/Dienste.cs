using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Application;

/// <summary>Anwendungsfälle und Schnittstellen.</summary>
public static class Dienste
{
    public static IServiceCollection AddApplication(this IServiceCollection dienste)
    {
        dienste.AddSingleton<Modulverwaltung>();
        return dienste;
    }
}
