namespace OwnLedger.Domain.Steuern;

/// <summary>Posten der Einnahmenüberschussrechnung. Die Zuordnung zu Zeilen des Formulars hängt vom Jahr ab und liegt getrennt.</summary>
public enum EurPosten
{
    // Einnahmen
    Betriebseinnahmen,
    AnlagenVerkauf,
    PrivateKfzNutzung,
    SonstigeEntnahmen,
    UmsatzsteuerErstattung,

    // Ausgaben
    Waren,
    Fremdleistungen,
    Personal,
    AfaUnbeweglich,
    AfaImmateriell,
    AfaBeweglich,
    Gwg,
    Sammelposten,
    Restbuchwert,
    Raummiete,
    RaumSonstige,
    Telekommunikation,
    Reisekosten,
    Fortbildung,
    Beratung,
    MieteBeweglich,
    BeitraegeVersicherungen,
    Edv,
    Arbeitsmittel,
    Werbung,
    Instandhaltung,
    VerpackungTransport,
    Schuldzinsen,
    UmsatzsteuerZahlung,
    Uebrige,
    Geschenke,
    Bewirtung,
    Verpflegung,
    Arbeitszimmer,
    Gewerbesteuer,
    NichtAbziehbar,
    KfzLeasing,
    KfzSteuerVersicherung,
    KfzSonstige,
    KfzFahrtenPrivatwagen,

    /// <summary>Anschaffung von Anlagevermögen. Kein Posten der EÜR, sie wirkt erst über die Abschreibung.</summary>
    Anlagekauf,
}
