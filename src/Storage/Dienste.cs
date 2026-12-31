using Buchhaltung.Application;
using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Storage;

/// <summary>Speicherorte, Abgleich und Backup (ab Paket 1.6).</summary>
public static class Dienste
{
    public static IServiceCollection AddStorage(this IServiceCollection dienste)
    {
        dienste.AddSingleton<IGeraeteEinstellungen, GeraeteEinstellungen>();
        return dienste;
    }
}
