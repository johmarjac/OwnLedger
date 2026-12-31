using System.Globalization;
using System.Xml;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Schreibt festgeschriebene Rechnungen als CII nach EN 16931. Geprüft wird das Ergebnis in den Tests mit dem Validator der KoSIT.</summary>
internal static class ERechnungSchreiber
{
    public const string En16931 = "urn:cen.eu:en16931:2017";
    public const string XRechnung = En16931 + "#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";

    private const string Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private const string Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private const string Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

    /// <summary>Angaben, die über die Rechnungspflichten hinaus nur die XRechnung verlangt.</summary>
    public static IReadOnlyList<string> FehltFuerXRechnung(Rechnung r)
    {
        var fehlt = new List<string>();
        if (Referenz(r).Length == 0) fehlt.Add("Käuferreferenz oder Leitweg-ID des Kunden");
        if (r.Aussteller!.Email.Length == 0) fehlt.Add("deine E-Mail-Adresse");
        if (r.Aussteller.Telefon.Length == 0) fehlt.Add("deine Telefonnummer");
        if (r.Aussteller.Iban.Length == 0) fehlt.Add("deine IBAN");
        if (r.Empfaenger!.Email.Length == 0) fehlt.Add("E-Mail-Adresse des Kunden");
        return fehlt;
    }

    public static byte[] Schreiben(Rechnung r, string profil)
    {
        using var ziel = new MemoryStream();
        using (var x = XmlWriter.Create(ziel, new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false), CheckCharacters = true }))
        {
            x.WriteStartElement("rsm", "CrossIndustryInvoice", Rsm);
            x.WriteAttributeString("xmlns", "ram", null, Ram);
            x.WriteAttributeString("xmlns", "udt", null, Udt);
            x.WriteAttributeString("xmlns", "qdt", null, Qdt);

            x.WriteStartElement("ExchangedDocumentContext", Rsm);
            Block(x, "BusinessProcessSpecifiedDocumentContextParameter", () => Text(x, "ID", "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"));
            Block(x, "GuidelineSpecifiedDocumentContextParameter", () => Text(x, "ID", profil));
            x.WriteEndElement();

            x.WriteStartElement("ExchangedDocument", Rsm);
            Text(x, "ID", r.Nummer!);
            Text(x, "TypeCode", r.IstStorno ? "384" : "380");
            Datum(x, "IssueDateTime", r.Datum);
            foreach (var hinweis in new[] { r.Einleitung, r.Schlusstext }.Where(t => !string.IsNullOrWhiteSpace(t))) Block(x, "IncludedNote", () => Text(x, "Content", hinweis.Trim()));
            x.WriteEndElement();

            x.WriteStartElement("SupplyChainTradeTransaction", Rsm);
            for (var i = 0; i < r.Posten.Count; i++) Posten(x, r, r.Posten[i], i + 1);
            Vertrag(x, r);
            Lieferung(x, r);
            Abrechnung(x, r);
            x.WriteEndElement();
            x.WriteEndElement();
        }
        return ziel.ToArray();
    }

    private static void Posten(XmlWriter x, Rechnung r, Rechnungsposten p, int nr) => Block(x, "IncludedSupplyChainTradeLineItem", () =>
    {
        Block(x, "AssociatedDocumentLineDocument", () => Text(x, "LineID", nr.ToString(CultureInfo.InvariantCulture)));
        var zeilen = p.Text.Trim().Split('\n', 2, StringSplitOptions.TrimEntries);
        Block(x, "SpecifiedTradeProduct", () =>
        {
            Text(x, "Name", zeilen[0]);
            if (zeilen.Length > 1) Text(x, "Description", zeilen[1]);
        });
        Block(x, "SpecifiedLineTradeAgreement", () => Block(x, "NetPriceProductTradePrice", () => Text(x, "ChargeAmount", Zahl(p.Einzelpreis))));
        Block(x, "SpecifiedLineTradeDelivery", () => Text(x, "BilledQuantity", Zahl(p.Menge), ("unitCode", Einheitscode(p.Einheit))));
        Block(x, "SpecifiedLineTradeSettlement", () =>
        {
            Block(x, "ApplicableTradeTax", () =>
            {
                Text(x, "TypeCode", "VAT");
                Text(x, "CategoryCode", Kategorie(r.Steuerfall, p.Satz));
                Satz(x, r.Steuerfall, p.Satz);
            });
            if (p.Rabatt.Cent != 0)
                Block(x, "SpecifiedTradeAllowanceCharge", () =>
                {
                    Block(x, "ChargeIndicator", () => x.WriteElementString("Indicator", Udt, "false"));
                    Text(x, "CalculationPercent", Zahl(p.RabattProzent));
                    Text(x, "BasisAmount", Zahl(p.Grundbetrag));
                    Text(x, "ActualAmount", Zahl(p.Rabatt));
                    Text(x, "Reason", "Rabatt");
                });
            Block(x, "SpecifiedTradeSettlementLineMonetarySummation", () => Text(x, "LineTotalAmount", Zahl(p.Netto)));
        });
    });

    private static void Vertrag(XmlWriter x, Rechnung r) => Block(x, "ApplicableHeaderTradeAgreement", () =>
    {
        var (a, k) = (r.Aussteller!, r.Empfaenger!);
        // Bei nicht steuerbaren Umsätzen (Kategorie O) verbietet die Norm USt-IdNrn.
        var mitUstId = Kategorie(r.Steuerfall, 0) != "O";
        if (Referenz(r).Length > 0) Text(x, "BuyerReference", Referenz(r));
        Block(x, "SellerTradeParty", () =>
        {
            // Ohne USt-IdNr. verlangt die Norm eine andere Kennung des Ausstellers (BR-CO-26).
            if (a.UstId.Length == 0 || !mitUstId) Text(x, "ID", a.Steuernummer.Length > 0 ? a.Steuernummer : a.UstId);
            Text(x, "Name", a.Name);
            Kontaktdaten(x, a.Inhaber.Length > 0 ? a.Inhaber : a.Name, a.Telefon, a.Email);
            Anschrift(x, a.Strasse, "", a.Plz, a.Ort, "DE");
            Adresse(x, a.Email);
            if (a.Steuernummer.Length > 0) Block(x, "SpecifiedTaxRegistration", () => Text(x, "ID", a.Steuernummer, ("schemeID", "FC")));
            if (a.UstId.Length > 0 && mitUstId) Block(x, "SpecifiedTaxRegistration", () => Text(x, "ID", a.UstId, ("schemeID", "VA")));
        });
        Block(x, "BuyerTradeParty", () =>
        {
            Text(x, "Name", k.Name);
            Anschrift(x, k.Strasse, k.Zusatz, k.Plz, k.Ort, k.Land);
            Adresse(x, k.Email);
            if (k.UstId.Length > 0 && mitUstId) Block(x, "SpecifiedTaxRegistration", () => Text(x, "ID", k.UstId, ("schemeID", "VA")));
        });
    });

    private static void Lieferung(XmlWriter x, Rechnung r) => Block(x, "ApplicableHeaderTradeDelivery", () =>
    {
        var k = r.Empfaenger!;
        if (r.Steuerfall is Steuerfall.LieferungEu or Steuerfall.Ausfuhr)
            Block(x, "ShipToTradeParty", () => { Text(x, "Name", k.Name); Anschrift(x, k.Strasse, k.Zusatz, k.Plz, k.Ort, k.Land); });
        if (r.LeistungBis is null || r.LeistungBis == r.LeistungVon) Block(x, "ActualDeliverySupplyChainEvent", () => Datum(x, "OccurrenceDateTime", r.LeistungVon));
    });

    private static void Abrechnung(XmlWriter x, Rechnung r) => Block(x, "ApplicableHeaderTradeSettlement", () =>
    {
        var a = r.Aussteller!;
        Text(x, "PaymentReference", r.Nummer!);
        Text(x, "InvoiceCurrencyCode", "EUR");
        if (a.Iban.Length > 0)
            Block(x, "SpecifiedTradeSettlementPaymentMeans", () =>
            {
                Text(x, "TypeCode", "58");
                Block(x, "PayeePartyCreditorFinancialAccount", () => { Text(x, "IBANID", a.Iban); Text(x, "AccountName", a.Inhaber.Length > 0 ? a.Inhaber : a.Name); });
                if (a.Bic.Length > 0) Block(x, "PayeeSpecifiedCreditorFinancialInstitution", () => Text(x, "BICID", a.Bic));
            });
        foreach (var g in r.Gruppen)
            Block(x, "ApplicableTradeTax", () =>
            {
                Text(x, "CalculatedAmount", Zahl(g.Steuer));
                Text(x, "TypeCode", "VAT");
                if (r.Pflichthinweis.Length > 0) Text(x, "ExemptionReason", r.Pflichthinweis);
                Text(x, "BasisAmount", Zahl(g.Netto));
                Text(x, "CategoryCode", Kategorie(r.Steuerfall, g.Satz));
                if (Grund(r.Steuerfall) is { } grund) Text(x, "ExemptionReasonCode", grund);
                Text(x, "RateApplicablePercent", Zahl(g.Satz));
            });
        if (r.LeistungBis is { } bis && bis != r.LeistungVon) Block(x, "BillingSpecifiedPeriod", () => { Datum(x, "StartDateTime", r.LeistungVon); Datum(x, "EndDateTime", bis); });
        if (!r.IstStorno)
            Block(x, "SpecifiedTradePaymentTerms", () => Datum(x, "DueDateDateTime", r.Faellig));
        Block(x, "SpecifiedTradeSettlementHeaderMonetarySummation", () =>
        {
            Text(x, "LineTotalAmount", Zahl(r.Netto));
            Text(x, "TaxBasisTotalAmount", Zahl(r.Netto));
            Text(x, "TaxTotalAmount", Zahl(r.Steuer), ("currencyID", "EUR"));
            Text(x, "GrandTotalAmount", Zahl(r.Brutto));
            Text(x, "DuePayableAmount", Zahl(r.Brutto));
        });
        if (r.StornoNummer is { } nummer)
            Block(x, "InvoiceReferencedDocument", () =>
            {
                Text(x, "IssuerAssignedID", nummer);
                if (r.StornoDatum is { } tag) Block(x, "FormattedIssueDateTime", () => Tagwert(x, "DateTimeString", Qdt, tag));
            });
    });

    private static string Referenz(Rechnung r) => (r.Kaeuferreferenz.Length > 0 ? r.Kaeuferreferenz : r.Empfaenger!.Kaeuferreferenz).Trim();

    private static void Kontaktdaten(XmlWriter x, string name, string telefon, string email) => Block(x, "DefinedTradeContact", () =>
    {
        Text(x, "PersonName", name);
        if (telefon.Length > 0) Block(x, "TelephoneUniversalCommunication", () => Text(x, "CompleteNumber", telefon));
        if (email.Length > 0) Block(x, "EmailURIUniversalCommunication", () => Text(x, "URIID", email));
    });

    private static void Anschrift(XmlWriter x, string strasse, string zusatz, string plz, string ort, string land) => Block(x, "PostalTradeAddress", () =>
    {
        Text(x, "PostcodeCode", plz);
        Text(x, "LineOne", strasse);
        if (zusatz.Length > 0) Text(x, "LineTwo", zusatz);
        Text(x, "CityName", ort);
        Text(x, "CountryID", land.Length > 0 ? land : "DE");
    });

    private static void Adresse(XmlWriter x, string email)
    {
        if (email.Length > 0) Block(x, "URIUniversalCommunication", () => Text(x, "URIID", email, ("schemeID", "EM")));
    }

    private static void Satz(XmlWriter x, Steuerfall fall, decimal satz)
    {
        var kategorie = Kategorie(fall, satz);
        if (kategorie != "O") Text(x, "RateApplicablePercent", kategorie == "S" ? Zahl(satz) : "0");
    }

    /// <summary>Steuerkategorie nach UNTDID 5305.</summary>
    private static string Kategorie(Steuerfall fall, decimal satz) => fall switch
    {
        Steuerfall.Steuerpflichtig => satz == 0 ? "Z" : "S",
        Steuerfall.Ausfuhr => "G",
        Steuerfall.LieferungEu => "K",
        Steuerfall.LeistungEu or Steuerfall.EmpfaengerSchuldet => "AE",
        Steuerfall.LeistungAusland or Steuerfall.Ohne => "O",
        _ => "E",
    };

    private static string? Grund(Steuerfall fall) => fall switch
    {
        Steuerfall.Ausfuhr => "VATEX-EU-G",
        Steuerfall.LieferungEu => "VATEX-EU-IC",
        Steuerfall.LeistungEu or Steuerfall.EmpfaengerSchuldet => "VATEX-EU-AE",
        Steuerfall.LeistungAusland or Steuerfall.Ohne => "VATEX-EU-O",
        _ => null,
    };

    /// <summary>Codes nach UN/ECE Rec 20.</summary>
    internal static string Einheitscode(Einheit e) => e switch
    {
        Einheit.Stunde => "HUR",
        Einheit.Tag => "DAY",
        Einheit.Woche => "WEE",
        Einheit.Monat => "MON",
        Einheit.Pauschal => "LS",
        Einheit.Kilometer => "KMT",
        Einheit.Kilogramm => "KGM",
        Einheit.Meter => "MTR",
        Einheit.Quadratmeter => "MTK",
        Einheit.Kubikmeter => "MTQ",
        Einheit.Liter => "LTR",
        _ => "H87",
    };

    private static string Zahl(Geldbetrag b) => b.Euro.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Zahl(decimal d) => d.ToString("0.00##", CultureInfo.InvariantCulture);

    private static void Block(XmlWriter x, string name, Action inhalt)
    {
        x.WriteStartElement(name, Ram);
        inhalt();
        x.WriteEndElement();
    }

    private static void Text(XmlWriter x, string name, string wert, (string Name, string Wert)? attribut = null)
    {
        x.WriteStartElement(name, Ram);
        if (attribut is { } a) x.WriteAttributeString(a.Name, a.Wert);
        x.WriteString(wert);
        x.WriteEndElement();
    }

    private static void Datum(XmlWriter x, string name, DateOnly tag) => Block(x, name, () => Tagwert(x, "DateTimeString", Udt, tag));

    private static void Tagwert(XmlWriter x, string name, string raum, DateOnly tag)
    {
        x.WriteStartElement(name, raum);
        x.WriteAttributeString("format", "102");
        x.WriteString(tag.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        x.WriteEndElement();
    }
}
