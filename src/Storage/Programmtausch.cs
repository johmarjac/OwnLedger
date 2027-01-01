using OwnLedger.Application;

namespace OwnLedger.Storage;

/// <summary>Ersetzt das laufende Programm. Windows lässt es nicht überschreiben, aber umbenennen.</summary>
public static class Programmtausch
{
    private const string Alt = ".alt", Neu = ".neu";

    /// <summary>Danach liegt unter <paramref name="programm"/> die neue Version. Scheitert es, bleibt die alte.</summary>
    public static void Tauschen(string programm, string update)
    {
        try
        {
            // Erst daneben kopieren: Der Platz kann fehlen oder der Ordner auf einem anderen Laufwerk liegen.
            File.Copy(update, programm + Neu, overwrite: true);
            File.Move(programm, programm + Alt, overwrite: true);
            try { File.Move(programm + Neu, programm); }
            catch
            {
                File.Move(programm + Alt, programm);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(programm + Neu); }
            catch (Exception f) when (f is IOException or UnauthorizedAccessException) { }
            throw new FachlicherFehler("Das Update ließ sich nicht installieren, weil OwnLedger in seinem Ordner nichts ändern darf. Verschiebe das Programm zum Beispiel in deinen Benutzerordner.", e);
        }
    }

    /// <summary>Löscht die vorige Version. Kurz nach einem Neustart läuft sie vielleicht noch.</summary>
    public static async Task Aufraeumen(string programm)
    {
        for (var i = 0; i < 20 && File.Exists(programm + Alt); i++)
        {
            try { File.Delete(programm + Alt); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
    }
}
