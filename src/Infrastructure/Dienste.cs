using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure;

/// <summary>Datenbank, PDF, E-Rechnung und Import.</summary>
public static class Dienste
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection dienste)
    {
        dienste.AddSingleton<Datenbank>();
        dienste.AddSingleton<IDatenbank>(d => d.GetRequiredService<Datenbank>());
        dienste.AddSingleton<IAenderungsprotokoll, Aenderungsprotokoll>();
        return dienste;
    }
}
