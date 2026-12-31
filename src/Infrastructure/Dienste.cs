using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Infrastructure;

/// <summary>Datenbank, PDF, E-Rechnung und Import (ab Paket 1.4).</summary>
public static class Dienste
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection dienste)
    {
        return dienste;
    }
}
