using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OwnLedger.Application;
using OwnLedger.Presentation.Anlagen;
using OwnLedger.Presentation.Bank;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;
using OwnLedger.Presentation.Sperre;
using OwnLedger.Presentation.Steuern;
using OwnLedger.Presentation.Stammdaten;
using OwnLedger.Presentation.Uebersicht;

namespace OwnLedger.Presentation;

/// <summary>Oberfläche: Ansichten und ViewModels.</summary>
public static class Dienste
{
    public static IServiceCollection AddPresentation(this IServiceCollection dienste)
    {
        dienste.TryAddSingleton<IGeraet, EinfachesGeraet>();
        dienste.AddSingleton<Designwahl>();
        dienste.AddSingleton<Autosperre>();
        dienste.AddSingleton<Dialogmodell>();
        dienste.AddSingleton<IDialoge>(d => d.GetRequiredService<Dialogmodell>());
        dienste.AddSingleton<Fensterdienst>();
        dienste.TryAddSingleton<IFensterdienst>(d => d.GetRequiredService<Fensterdienst>());
        dienste.AddSingleton<Abgleichsteuerung>();
        dienste.AddSingleton<Updatesteuerung>();
        dienste.AddSingleton<Belegsteuerung>();
        dienste.AddSingleton<Buchungsdienste>();
        dienste.AddSingleton<ISeite, UebersichtSeite>();
        dienste.AddSingleton<Rechnungsdienste>();
        dienste.AddSingleton<ISeite, RechnungenSeite>();
        dienste.AddSingleton<ISeite, BuchungenSeite>();
        dienste.AddSingleton<ISeite, BankSeite>();
        dienste.AddSingleton<ISeite, BelegeSeite>();
        dienste.AddSingleton<ISeite, AnlagenSeite>();
        dienste.AddSingleton<ISeite, SteuernSeite>();
        dienste.AddSingleton<ISeite, KontakteSeite>();
        dienste.AddSingleton<ISeite, StammdatenSeite>();
        dienste.AddSingleton<ISeite, EinstellungenSeite>();
        dienste.AddSingleton<SperrModell>();
        dienste.AddSingleton<HauptModell>();
        dienste.AddSingleton<WurzelModell>();
        return dienste;
    }
}
