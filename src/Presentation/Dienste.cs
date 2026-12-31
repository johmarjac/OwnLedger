using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Presentation;

/// <summary>Oberfläche: Ansichten und ViewModels.</summary>
public static class Dienste
{
    public static IServiceCollection AddPresentation(this IServiceCollection dienste)
    {
        dienste.AddSingleton<Designwahl>();
        dienste.AddSingleton<ISeite, EinstellungenSeite>();
        dienste.AddTransient<HauptModell>();
        return dienste;
    }
}
