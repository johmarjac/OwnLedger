using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using OwnLedger.Application.Rechnungen;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Liest empfangene E-Rechnungen in den Formaten CII (auch in ZUGFeRD-PDFs) und UBL.</summary>
public sealed class ERechnungsleser : IERechnungsleser
{
    public ERechnung? Lesen(byte[] datei)
    {
        try
        {
            if (!datei.AsSpan().StartsWith("%PDF-"u8)) return AusXml(datei, "XRechnung (XML)");
            return AusPdf(datei).Select(x => AusXml(x, "ZUGFeRD (PDF mit XML)")).FirstOrDefault(r => r is not null);
        }
        // Fremde Dateien dürfen beliebig kaputt sein. Der Beleg bleibt trotzdem als Original erhalten.
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal static IEnumerable<byte[]> AusPdf(byte[] pdf)
    {
        using var dokument = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        return [.. dokument.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(d => d.Elements.ContainsKey("/EF") && (d.Elements.GetString("/UF") + d.Elements.GetString("/F")).Contains(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(d => (Ziel(d.Elements["/EF"]) as PdfDictionary)?.Elements["/F"]).Select(Ziel).OfType<PdfDictionary>()
            .Where(d => d.Stream is not null).Select(d => d.Stream!.UnfilteredValue)];
    }

    private static PdfItem? Ziel(PdfItem? wert) => wert is PdfReference verweis ? verweis.Value : wert;

    private static ERechnung? AusXml(byte[] xml, string format)
    {
        // Keine DTD und keine fremden Quellen: Eine Rechnung darf beim Öffnen nichts nachladen.
        using var leser = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 50_000_000 });
        var wurzel = XDocument.Load(leser).Root!;
        return wurzel.Name.LocalName switch
        {
            "CrossIndustryInvoice" => Cii(wurzel, format),
            "Invoice" or "CreditNote" when wurzel.Name.NamespaceName.StartsWith("urn:oasis:names:specification:ubl", StringComparison.Ordinal) => Ubl(wurzel, format),
            _ => null,
        };
    }

    private static ERechnung Cii(XElement w, string format)
    {
        var geschaeft = Eins(w, "SupplyChainTradeTransaction");
        var vertrag = Eins(geschaeft, "ApplicableHeaderTradeAgreement");
        var lieferung = Eins(geschaeft, "ApplicableHeaderTradeDelivery");
        var a = Eins(geschaeft, "ApplicableHeaderTradeSettlement");
        var summe = Eins(a, "SpecifiedTradeSettlementHeaderMonetarySummation");
        var bedingungen = Alle(a, "SpecifiedTradePaymentTerms").ToList();
        var tag = Tag(Text(lieferung, "ActualDeliverySupplyChainEvent/OccurrenceDateTime/DateTimeString"));
        static ERechnungspartner partner(XElement? p) => new(Text(p, "Name"), Text(p, "PostalTradeAddress/LineOne"), Text(p, "PostalTradeAddress/PostcodeCode"), Text(p, "PostalTradeAddress/CityName"), Text(p, "PostalTradeAddress/CountryID"),
            Kennung(p, "VA"), Kennung(p, "FC"), Text(p, "DefinedTradeContact/EmailURIUniversalCommunication/URIID") is { Length: > 0 } e ? e : Text(p, "URIUniversalCommunication/URIID"));
        return new(format, Text(w, "ExchangedDocument/ID"), Tag(Text(w, "ExchangedDocument/IssueDateTime/DateTimeString")), Text(w, "ExchangedDocument/TypeCode"), Text(a, "InvoiceCurrencyCode"),
            partner(Eins(vertrag, "SellerTradeParty")), partner(Eins(vertrag, "BuyerTradeParty")),
            tag ?? Tag(Text(a, "BillingSpecifiedPeriod/StartDateTime/DateTimeString")), tag ?? Tag(Text(a, "BillingSpecifiedPeriod/EndDateTime/DateTimeString")),
            bedingungen.Select(b => Tag(Text(b, "DueDateDateTime/DateTimeString"))).FirstOrDefault(t => t is not null),
            Text(a, "SpecifiedTradeSettlementPaymentMeans/PayeePartyCreditorFinancialAccount/IBANID"), string.Join("\n", bedingungen.Select(b => Text(b, "Description")).Where(t => t.Length > 0)),
            [.. Alle(Eins(w, "ExchangedDocument"), "IncludedNote").Select(n => Text(n, "Content")).Where(t => t.Length > 0)],
            [.. Alle(geschaeft, "IncludedSupplyChainTradeLineItem").Select(p => new ERechnungsposten(
                Zusammen(Text(p, "SpecifiedTradeProduct/Name"), Text(p, "SpecifiedTradeProduct/Description")), Zahl(p, "SpecifiedLineTradeDelivery/BilledQuantity"),
                Eins(p, "SpecifiedLineTradeDelivery/BilledQuantity")?.Attribute("unitCode")?.Value ?? "", Zahl(p, "SpecifiedLineTradeAgreement/NetPriceProductTradePrice/ChargeAmount"),
                Zahl(p, "SpecifiedLineTradeSettlement/SpecifiedTradeSettlementLineMonetarySummation/LineTotalAmount"), ZahlOderNull(p, "SpecifiedLineTradeSettlement/ApplicableTradeTax/RateApplicablePercent")))],
            [.. Alle(a, "ApplicableTradeTax").Select(t => new ERechnungssteuer(Text(t, "CategoryCode"), ZahlOderNull(t, "RateApplicablePercent"), Zahl(t, "BasisAmount"), Zahl(t, "CalculatedAmount"), Text(t, "ExemptionReason")))],
            Zahl(summe, "LineTotalAmount"), Zahl(summe, "AllowanceTotalAmount"), Zahl(summe, "ChargeTotalAmount"), Zahl(summe, "TaxBasisTotalAmount"), Zahl(summe, "TaxTotalAmount"), Zahl(summe, "GrandTotalAmount"),
            Zahl(summe, "TotalPrepaidAmount"), Zahl(summe, "RoundingAmount"), Zahl(summe, "DuePayableAmount"));
    }

    private static ERechnung Ubl(XElement w, string format)
    {
        var gutschrift = w.Name.LocalName == "CreditNote";
        var summe = Eins(w, "LegalMonetaryTotal");
        static ERechnungspartner partner(XElement? p) => new(
            Text(p, "Party/PartyLegalEntity/RegistrationName") is { Length: > 0 } n ? n : Text(p, "Party/PartyName/Name"), Text(p, "Party/PostalAddress/StreetName"), Text(p, "Party/PostalAddress/PostalZone"), Text(p, "Party/PostalAddress/CityName"),
            Text(p, "Party/PostalAddress/Country/IdentificationCode"), Steuerkennung(p, true), Steuerkennung(p, false), Text(p, "Party/Contact/ElectronicMail") is { Length: > 0 } e ? e : Text(p, "Party/EndpointID"));
        var lieferung = Tag(Text(w, "Delivery/ActualDeliveryDate"));
        return new(format, Text(w, "ID"), Tag(Text(w, "IssueDate")), Text(w, gutschrift ? "CreditNoteTypeCode" : "InvoiceTypeCode"), Text(w, "DocumentCurrencyCode"),
            partner(Eins(w, "AccountingSupplierParty")), partner(Eins(w, "AccountingCustomerParty")),
            lieferung ?? Tag(Text(w, "InvoicePeriod/StartDate")), lieferung ?? Tag(Text(w, "InvoicePeriod/EndDate")),
            Tag(Text(w, "DueDate")) ?? Tag(Text(w, "PaymentMeans/PaymentDueDate")), Text(w, "PaymentMeans/PayeeFinancialAccount/ID"), Text(w, "PaymentTerms/Note"),
            [.. Alle(w, "Note").Select(n => n.Value.Trim()).Where(t => t.Length > 0)],
            [.. Alle(w, gutschrift ? "CreditNoteLine" : "InvoiceLine").Select(p => new ERechnungsposten(
                Zusammen(Text(p, "Item/Name"), Text(p, "Item/Description")), Zahl(p, gutschrift ? "CreditedQuantity" : "InvoicedQuantity"),
                Eins(p, gutschrift ? "CreditedQuantity" : "InvoicedQuantity")?.Attribute("unitCode")?.Value ?? "", Zahl(p, "Price/PriceAmount"), Zahl(p, "LineExtensionAmount"), ZahlOderNull(p, "Item/ClassifiedTaxCategory/Percent")))],
            [.. Alle(w, "TaxTotal").SelectMany(t => Alle(t, "TaxSubtotal")).Select(t => new ERechnungssteuer(Text(t, "TaxCategory/ID"), ZahlOderNull(t, "TaxCategory/Percent"), Zahl(t, "TaxableAmount"), Zahl(t, "TaxAmount"), Text(t, "TaxCategory/TaxExemptionReason")))],
            Zahl(summe, "LineExtensionAmount"), Zahl(summe, "AllowanceTotalAmount"), Zahl(summe, "ChargeTotalAmount"), Zahl(summe, "TaxExclusiveAmount"),
            Zahl(Alle(w, "TaxTotal").FirstOrDefault(t => Alle(t, "TaxSubtotal").Any()) ?? Eins(w, "TaxTotal"), "TaxAmount"), Zahl(summe, "TaxInclusiveAmount"), Zahl(summe, "PrepaidAmount"), Zahl(summe, "PayableRoundingAmount"), Zahl(summe, "PayableAmount"));
    }

    private static IEnumerable<XElement> Alle(XElement? e, string name) => e?.Elements().Where(k => k.Name.LocalName == name) ?? [];
    private static XElement? Eins(XElement? e, string pfad) => pfad.Split('/').Aggregate(e, (stand, name) => Alle(stand, name).FirstOrDefault());
    private static string Text(XElement? e, string pfad) => Eins(e, pfad)?.Value.Trim() ?? "";
    private static string Zusammen(string name, string zusatz) => zusatz.Length > 0 && zusatz != name ? name + "\n" + zusatz : name;
    private static string Kennung(XElement? p, string art) => Alle(p, "SpecifiedTaxRegistration").Select(r => Eins(r, "ID")).FirstOrDefault(i => i?.Attribute("schemeID")?.Value == art)?.Value.Trim() ?? "";
    private static string Steuerkennung(XElement? p, bool ustId) => Alle(Eins(p, "Party"), "PartyTaxScheme").Where(s => Text(s, "TaxScheme/ID") == "VAT" == ustId).Select(s => Text(s, "CompanyID")).FirstOrDefault() ?? "";
    private static decimal Zahl(XElement? e, string pfad) => ZahlOderNull(e, pfad) ?? 0;
    private static decimal? ZahlOderNull(XElement? e, string pfad) => decimal.TryParse(Text(e, pfad), NumberStyles.Number, CultureInfo.InvariantCulture, out var z) ? z : null;
    private static DateOnly? Tag(string text) => DateOnly.TryParseExact(text.Length > 10 ? text[..10] : text, ["yyyyMMdd", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
}
