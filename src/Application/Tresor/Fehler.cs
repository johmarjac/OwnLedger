namespace OwnLedger.Application.Tresor;

public sealed class FalscherSchluesselException(string meldung) : FachlicherFehler(meldung);

public sealed class KopfBeschaedigtException(string meldung) : FachlicherFehler(meldung);
