namespace OwnLedger.Application;

/// <summary>Fehler, dessen Meldung für den Benutzer gedacht ist und unverändert angezeigt werden darf.</summary>
public class FachlicherFehler(string meldung, Exception? ursache = null) : Exception(meldung, ursache);
