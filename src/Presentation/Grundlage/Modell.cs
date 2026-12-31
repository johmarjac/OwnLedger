using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using OwnLedger.Application;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>Basis aller ViewModels.</summary>
public abstract partial class Modell(IDialoge dialoge) : ObservableObject
{
    protected IDialoge Dialoge { get; } = dialoge;

    /// <summary>Während einer Aktion sind die Schaltflächen gesperrt.</summary>
    [ObservableProperty] private bool _beschaeftigt;

    /// <summary>Führt eine Aktion aus und zeigt Fehler verständlich an. Liefert false, wenn sie nicht zu Ende lief.</summary>
    protected async Task<bool> Ausfuehren(Func<Task> aktion)
    {
        if (Beschaeftigt) return false;
        Beschaeftigt = true;
        try
        {
            await aktion();
            return true;
        }
        catch (FachlicherFehler e)
        {
            Dialoge.Melden(e.Message, fehler: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // Nur Art und Stelle, nie Inhalte: Meldungen können Geschäftsdaten enthalten.
            Trace.TraceError($"{e.GetType().Name} in {GetType().Name}\n{e.StackTrace}");
            Dialoge.Melden($"Das hat nicht geklappt ({e.GetType().Name}). Es wurde nichts gespeichert.", fehler: true);
        }
        finally
        {
            Beschaeftigt = false;
        }
        return false;
    }

    protected Task<bool> Ausfuehren(Action aktion) => Ausfuehren(() => { aktion(); return Task.CompletedTask; });
}
