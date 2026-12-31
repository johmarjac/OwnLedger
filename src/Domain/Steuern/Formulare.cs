namespace OwnLedger.Domain.Steuern;

/// <summary>
/// Fundstellen in den amtlichen Formularen. Hier steht nur, was belegt ist, sonst gibt es keine Angabe.
/// Quellen: Anlage EÜR 2025 und 2026 nach der Hilfe von ELSTER (help_euer_ufa_77_2025, help_euer_ufa_77_2026). Nennt sie nur einen Bereich, steht hier der Bereich.
/// Raummiete und Telekommunikation sind die jeweils erste Zeile ihres Bereichs.
/// Umsatzsteuer-Voranmeldung 2026 nach dem Vordruck USt 1 A 2026 (BMF 29.12.2025, III C 3 - S 7344/00039/007/036), abgelesen über die Kennzahlentabelle des Projekts steuerbote.
/// 2027 hat dieselben Kennzahlen (ERiC 45.2.6.0, ebenfalls über steuerbote) und dieselben Zeilen (help_ustva_2027).
/// </summary>
public static class Formulare
{
    private static readonly Dictionary<string, (int Von, int Bis)> Eur2026 = new()
    {
        [Eur.Kleinunternehmer] = (12, 12),
        [Eur.Steuerpflichtig] = (15, 15),
        [Eur.Steuerfrei] = (16, 16),
        [Eur.Umsatzsteuer] = (17, 17),
        [nameof(EurPosten.UmsatzsteuerErstattung)] = (18, 18),
        [nameof(EurPosten.AnlagenVerkauf)] = (19, 19),
        [nameof(EurPosten.PrivateKfzNutzung)] = (20, 20),
        [nameof(EurPosten.SonstigeEntnahmen)] = (21, 21),
        [nameof(EurPosten.Waren)] = (29, 29),
        [nameof(EurPosten.Fremdleistungen)] = (30, 30),
        [nameof(EurPosten.Personal)] = (31, 31),
        [nameof(EurPosten.AfaUnbeweglich)] = (32, 32),
        [nameof(EurPosten.AfaImmateriell)] = (33, 34),
        [nameof(EurPosten.AfaBeweglich)] = (33, 34),
        [nameof(EurPosten.Gwg)] = (37, 37),
        [nameof(EurPosten.Sammelposten)] = (38, 38),
        [nameof(EurPosten.Restbuchwert)] = (39, 39),
        [nameof(EurPosten.Raummiete)] = (40, 40),
        [nameof(EurPosten.RaumSonstige)] = (42, 42),
        [nameof(EurPosten.Telekommunikation)] = (44, 44),
        [nameof(EurPosten.Reisekosten)] = (45, 45),
        [nameof(EurPosten.Fortbildung)] = (46, 55),
        [nameof(EurPosten.Beratung)] = (46, 55),
        [nameof(EurPosten.MieteBeweglich)] = (46, 55),
        [nameof(EurPosten.BeitraegeVersicherungen)] = (46, 55),
        [nameof(EurPosten.Edv)] = (46, 55),
        [nameof(EurPosten.Arbeitsmittel)] = (46, 55),
        [nameof(EurPosten.Instandhaltung)] = (46, 55),
        [nameof(EurPosten.VerpackungTransport)] = (46, 55),
        [nameof(EurPosten.Werbung)] = (46, 55),
        [nameof(EurPosten.Schuldzinsen)] = (56, 57),
        [Eur.Vorsteuer] = (58, 58),
        [nameof(EurPosten.UmsatzsteuerZahlung)] = (59, 59),
        [nameof(EurPosten.Uebrige)] = (61, 61),
        [nameof(EurPosten.Geschenke)] = (63, 63),
        [nameof(EurPosten.Bewirtung)] = (64, 64),
        [nameof(EurPosten.Verpflegung)] = (65, 65),
        [nameof(EurPosten.Arbeitszimmer)] = (66, 67),
        [nameof(EurPosten.NichtAbziehbar)] = (68, 68),
        [nameof(EurPosten.Gewerbesteuer)] = (68, 68),
        [nameof(EurPosten.KfzLeasing)] = (69, 71),
        [nameof(EurPosten.KfzSteuerVersicherung)] = (69, 71),
        [nameof(EurPosten.KfzSonstige)] = (69, 71),
        [nameof(EurPosten.KfzFahrtenPrivatwagen)] = (72, 72),
    };

    private static readonly Dictionary<UstFeld, (int Zeile, string Kennzahl)> Voranmeldung2026 = new()
    {
        [UstFeld.Umsatz19] = (13, "81"),
        [UstFeld.Umsatz7] = (14, "86"),
        [UstFeld.Umsatz0] = (15, "87"),
        [UstFeld.UmsatzAndere] = (16, "35 und 36"),
        [UstFeld.LieferungEu] = (19, "41"),
        [UstFeld.Ausfuhr] = (22, "43"),
        [UstFeld.Steuerfrei] = (23, "48"),
        [UstFeld.Erwerb19] = (25, "89"),
        [UstFeld.Erwerb7] = (26, "93"),
        [UstFeld.ErwerbAndere] = (28, "95 und 98"),
        [UstFeld.ReverseChargeEu] = (30, "46 und 47"),
        [UstFeld.ReverseChargeSonstige] = (32, "84 und 85"),
        [UstFeld.EmpfaengerSchuldet] = (34, "60"),
        [UstFeld.LeistungEu] = (35, "21"),
        [UstFeld.LeistungAusland] = (36, "45"),
        [UstFeld.Vorsteuer] = (38, "66"),
        [UstFeld.VorsteuerErwerb] = (39, "61"),
        [UstFeld.VorsteuerEinfuhr] = (40, "62"),
        [UstFeld.VorsteuerReverseCharge] = (41, "67"),
    };

    public static bool KenntEur(int jahr) => jahr is 2025 or 2026;
    public static bool KenntVoranmeldung(int jahr) => jahr is 2026 or 2027;

    /// <summary>Zeile der Anlage EÜR, leer wenn für das Jahr nichts hinterlegt ist.</summary>
    public static string Stelle(this EurFeld feld, int jahr)
    {
        if (!KenntEur(jahr) || !Eur2026.TryGetValue(feld.Schluessel, out var z)) return "";
        if (jahr == 2025)
        {
            // Ab den Ausgaben liegt alles eine Zeile höher. Für Waren nennt ELSTER Zeile 27, die Lücke bis Zeile 29 lässt aber auch 28 zu.
            if (feld.Schluessel == nameof(EurPosten.Waren)) z = (27, 28);
            else if (z.Von > 29) z = (z.Von - 1, z.Bis - 1);
        }
        return z.Von == z.Bis ? $"Zeile {z.Von}" : $"Zeilen {z.Von} bis {z.Bis}";
    }

    /// <summary>Kennzahl und Zeile der Voranmeldung. Die Jahreserklärung ist ein anderes Formular und hat keine Angabe.</summary>
    public static string Stelle(this UstFeld feld, Steuerzeitraum zeitraum) =>
        zeitraum.Art != Voranmeldung.Keine && KenntVoranmeldung(zeitraum.Jahr) && Voranmeldung2026.TryGetValue(feld, out var s) ? $"Kennzahl {s.Kennzahl}, Zeile {s.Zeile}" : "";

    /// <summary>Kennzahl der verbleibenden Vorauszahlung.</summary>
    public static string Zahllast(Steuerzeitraum zeitraum) => zeitraum.Art != Voranmeldung.Keine && KenntVoranmeldung(zeitraum.Jahr) ? "Kennzahl 83, Zeile 50" : "";
}
