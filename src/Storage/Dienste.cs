using OwnLedger.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.OneDrive;

namespace OwnLedger.Storage;

/// <summary>Speicherorte, Abgleich und Backup (ab Paket 1.6).</summary>
public static class Dienste
{
    public static IServiceCollection AddStorage(this IServiceCollection dienste)
    {
        dienste.AddSingleton<IGeraeteEinstellungen, GeraeteEinstellungen>();
        dienste.TryAddSingleton(TimeProvider.System);
        dienste.AddSingleton<Belegspeicher>();
        dienste.AddSingleton<IBelegspeicher>(d => d.GetRequiredService<Belegspeicher>());
        dienste.TryAddSingleton<IOrdnerAnbieter, DateiordnerAnbieter>();
        dienste.TryAddSingleton(new OneDriveZugang(OneDriveZugang.Registriert));
        dienste.AddSingleton<OneDriveKonto>();
        dienste.TryAddSingleton<IOneDrive>(d => d.GetRequiredService<OneDriveKonto>());
        dienste.TryAddSingleton(Updatequelle.GitHub);
        dienste.TryAddSingleton<IUpdates, Updates>();
        dienste.AddSingleton<ISpeicherortAnbieter, Speicherorte>();
        dienste.AddSingleton<ITresordienst, Tresordienst>();
        return dienste;
    }
}
