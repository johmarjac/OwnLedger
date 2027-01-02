using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Grundlage;

internal static class Exportausgabe
{
    /// <returns>Null bei Abbruch, false, wenn Belege fehlen. Darauf weist schon ein Dialog hin.</returns>
    public static async Task<bool?> Speichern(IFensterdienst fenster, ITresordienst tresor, IDialoge dialoge)
    {
        var fehlend = 0;
        if (!await fenster.DateiSpeichern("Export speichern", $"OwnLedger-{DateTime.Now:yyyy-MM-dd}.olbackup", ziel =>
            dialoge.WaehrendDessen("Export", "Alles wird verschlüsselt in eine Datei geschrieben. Fehlende Belege lädt OwnLedger dafür zuerst.", async u => fehlend = await tresor.Exportieren(ziel, u)))) return null;
        if (fehlend == 0) return true;
        await dialoge.Waehlen("Export unvollständig", $"Der Export ist gespeichert, aber {fehlend:N0} Belege fehlen darin. Sie liegen weder auf diesem Gerät noch am Speicherort.", "Verstanden");
        return false;
    }
}
