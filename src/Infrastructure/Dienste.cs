using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Bank;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Auswertungen;
using OwnLedger.Infrastructure.Bank;
using OwnLedger.Infrastructure.Buchen;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Infrastructure.Rechnungen;
using OwnLedger.Infrastructure.Stammdaten;

namespace OwnLedger.Infrastructure;

/// <summary>Datenbank, PDF, E-Rechnung und Import.</summary>
public static class Dienste
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection dienste)
    {
        dienste.AddSingleton<Datenbank>();
        dienste.AddSingleton<IDatenbank>(d => d.GetRequiredService<Datenbank>());
        dienste.AddSingleton<IAenderungsprotokoll, Aenderungsprotokoll>();
        dienste.AddSingleton<IStammdaten, Stammdatenverwaltung>();
        dienste.AddSingleton<IBuchungen, Buchungsverwaltung>();
        dienste.AddSingleton<IBelege, Belegverwaltung>();
        dienste.AddSingleton<IBelegtexte, Belegtexte>();
        dienste.AddSingleton<IRechnungen, Rechnungsverwaltung>();
        dienste.AddSingleton<IAngebote, Angebotsverwaltung>();
        dienste.AddSingleton<IMahnungen, Mahnwesen>();
        dienste.AddSingleton<IERechnungsleser, ERechnungsleser>();
        dienste.AddSingleton<IBankimport, Bankimport>();
        dienste.AddSingleton<IAnlagen, Anlagenverwaltung>();
        dienste.AddSingleton<IAuswertungen, Auswertungsdienst>();
        dienste.AddSingleton<IVollexport, Vollexport>();
        dienste.AddSingleton<IDatev, Datev>();
        return dienste;
    }
}
