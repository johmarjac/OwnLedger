namespace OwnLedger.Domain.Rechnungen;

/// <summary>Schreiben zu einer überfälligen Rechnung. Die erste Stufe ist eine freundliche Erinnerung.</summary>
/// <param name="Offen">Offener Rechnungsbetrag am Tag des Schreibens.</param>
/// <param name="Gebuehr">Mahnkosten oder die Pauschale nach § 288 Abs. 5 BGB.</param>
public sealed record Mahnung(long Id, long RechnungId, int Stufe, DateOnly Datum, DateOnly Frist, Geldbetrag Offen, Geldbetrag Gebuehr, Geldbetrag Zinsen, string Text)
{
    public const int HoechsteStufe = 3;

    public string Titel => Stufe switch { 1 => "Zahlungserinnerung", 2 => "Mahnung", _ => "Letzte Mahnung" };
    public Geldbetrag Summe => Offen + Gebuehr + Zinsen;

    public static string Vorlagentext(int stufe) => stufe switch
    {
        1 => "sicher ist es Ihrer Aufmerksamkeit entgangen, dass die folgende Rechnung noch offen ist. Falls Sie inzwischen gezahlt haben, betrachten Sie dieses Schreiben bitte als gegenstandslos.",
        2 => "auf meine Zahlungserinnerung habe ich leider keinen Zahlungseingang festgestellt. Bitte begleichen Sie den offenen Betrag.",
        _ => "trotz meiner Schreiben ist die folgende Rechnung weiterhin offen. Dies ist meine letzte Mahnung. Ohne Zahlung bis zum genannten Tag werde ich ohne weitere Ankündigung gerichtliche Schritte einleiten.",
    };

    public IReadOnlyList<string> Pruefen()
    {
        var fehler = new List<string>();
        void wenn(bool falsch, string text) { if (falsch) fehler.Add(text); }
        wenn(Stufe is < 1 or > HoechsteStufe, "Diese Mahnstufe gibt es nicht.");
        wenn(Offen.Cent <= 0, "Bei dieser Rechnung ist nichts mehr offen.");
        wenn(Frist <= Datum, "Die Zahlungsfrist muss nach dem Datum des Schreibens liegen.");
        wenn(Gebuehr.Cent < 0 || Zinsen.Cent < 0, "Mahnkosten und Zinsen dürfen nicht negativ sein.");
        wenn(Stufe == 1 && Summe != Offen, "Eine Zahlungserinnerung enthält noch keine Kosten.");
        return fehler;
    }
}
