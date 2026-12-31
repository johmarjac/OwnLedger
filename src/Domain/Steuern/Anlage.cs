using OwnLedger.Domain.Buchen;

namespace OwnLedger.Domain.Steuern;

public enum Anlagenart { Beweglich, Immateriell, Unbeweglich }

public enum Abschreibungsart
{
    /// <summary>Gleiche Jahresbeträge, § 7 Abs. 1 EStG.</summary>
    Linear,

    /// <summary>Fallende Jahresbeträge, § 7 Abs. 2 EStG, mit Übergang zu gleichen Beträgen nach Abs. 3, sobald das mehr ergibt.</summary>
    Degressiv,

    /// <summary>Fünf Jahre je ein Fünftel, § 6 Abs. 2a EStG.</summary>
    Sammelposten,

    /// <summary>Computer und Software im Jahr der Anschaffung, BMF vom 22.02.2022.</summary>
    Sofort,

    /// <summary>Nutzt sich nicht ab, zum Beispiel Grund und Boden.</summary>
    Keine,
}

/// <param name="Buchwert">Stand am Ende des Jahres.</param>
/// <param name="Restbuchwert">Was beim Ausscheiden noch übrig war und in diesem Jahr Betriebsausgabe wird.</param>
public sealed record Abschreibungsjahr(int Jahr, Geldbetrag Anfang, Geldbetrag Abschreibung, Geldbetrag Restbuchwert, Geldbetrag Buchwert);

/// <summary>Wirtschaftsgut des Anlagevermögens.</summary>
/// <param name="Kosten">Anschaffungskosten ohne abziehbare Vorsteuer.</param>
/// <param name="Jahre">Betriebsgewöhnliche Nutzungsdauer.</param>
/// <param name="Prozent">Satz der degressiven Abschreibung.</param>
/// <param name="UebernommenBis">Letztes Jahr, das schon in einem anderen Programm abgeschrieben wurde.</param>
/// <param name="Abgeschrieben">Summe der Abschreibungen bis zu diesem Jahr.</param>
/// <param name="AbgangAm">Tag von Verkauf, Entnahme oder Verschrottung.</param>
/// <param name="BuchungId">Ausgabe, mit der das Gut bezahlt wurde.</param>
public sealed record Anlage(
    long Id, string Name, Anlagenart Art, Abschreibungsart Methode, DateOnly AngeschafftAm, Geldbetrag Kosten, int Jahre = 0, decimal Prozent = 0,
    int? UebernommenBis = null, Geldbetrag Abgeschrieben = default, DateOnly? AbgangAm = null, long? BuchungId = null, string Notiz = "")
{
    public static readonly DateOnly DegressivVon = new(2025, 7, 1), DegressivBis = new(2027, 12, 31);

    /// <summary>§ 7 Abs. 2 EStG: höchstens das Dreifache des linearen Satzes und höchstens 30 %.</summary>
    public static decimal HoechstsatzDegressiv(int jahre) => jahre <= 0 ? 0 : Math.Min(30m, decimal.Round(300m / jahre, 2, MidpointRounding.ToZero));

    public EurPosten Posten => Methode == Abschreibungsart.Sammelposten ? EurPosten.Sammelposten : Art switch
    {
        Anlagenart.Beweglich => EurPosten.AfaBeweglich,
        Anlagenart.Immateriell => EurPosten.AfaImmateriell,
        _ => EurPosten.AfaUnbeweglich,
    };

    public IReadOnlyList<string> Pruefen()
    {
        var fehler = new List<string>();
        if (string.IsNullOrWhiteSpace(Name)) fehler.Add("Bitte gib eine Bezeichnung ein.");
        if (AngeschafftAm.Year is < 1950 or > 2100) fehler.Add("Bitte prüfe das Datum der Anschaffung.");
        if (Kosten.Cent <= 0) fehler.Add("Bitte gib die Anschaffungskosten ein.");
        if (Methode is Abschreibungsart.Linear or Abschreibungsart.Degressiv && Jahre is < 1 or > 100) fehler.Add("Bitte gib die Nutzungsdauer in Jahren ein.");
        if (AbgangAm < AngeschafftAm) fehler.Add("Der Abgang liegt vor der Anschaffung.");
        if (UebernommenBis is { } bis && (bis < AngeschafftAm.Year || bis >= (AbgangAm?.Year ?? int.MaxValue))) fehler.Add("Das letzte übernommene Jahr liegt zwischen Anschaffung und Abgang.");
        if (UebernommenBis is null && Abgeschrieben.Cent != 0) fehler.Add("Bitte gib an, bis zu welchem Jahr schon abgeschrieben wurde.");
        if (Abgeschrieben.Cent < 0 || Abgeschrieben.Cent > Kosten.Cent) fehler.Add("Die bisherige Abschreibung liegt zwischen null und den Anschaffungskosten.");
        switch (Methode)
        {
            case Abschreibungsart.Degressiv:
                if (Art != Anlagenart.Beweglich) fehler.Add("Degressiv lassen sich nur bewegliche Güter abschreiben (§ 7 Abs. 2 EStG).");
                // Für früher angeschaffte Güter galten andere Fassungen. Sie sind nur bei Übernahme aus einem anderen Programm möglich, dann zählt der damals gewählte Satz.
                if (UebernommenBis is null && (AngeschafftAm < DegressivVon || AngeschafftAm > DegressivBis)) fehler.Add("Degressiv geht nur bei Anschaffung vom 01.07.2025 bis 31.12.2027 (§ 7 Abs. 2 EStG).");
                if (Prozent <= 0 || Prozent > (UebernommenBis is null ? HoechstsatzDegressiv(Jahre) : 30)) fehler.Add($"Der degressive Satz darf höchstens {(UebernommenBis is null ? HoechstsatzDegressiv(Jahre) : 30):0.##} % betragen (§ 7 Abs. 2 EStG).");
                break;
            case Abschreibungsart.Sammelposten when Art != Anlagenart.Beweglich || Kosten.Euro is <= 250 or > 1000:
                fehler.Add("Ein Sammelposten ist nur für bewegliche Güter über 250 € bis 1.000 € netto möglich (§ 6 Abs. 2a EStG).");
                break;
            case Abschreibungsart.Sofort when Art == Anlagenart.Unbeweglich:
                fehler.Add("Sofort abschreiben lassen sich nur Computer und Software.");
                break;
        }
        return fehler;
    }

    /// <summary>Alle Jahre bis zum Ende der Abschreibung oder bis zum Abgang, höchstens bis zum angegebenen Jahr.</summary>
    public IReadOnlyList<Abschreibungsjahr> Plan(int bis)
    {
        var plan = new List<Abschreibungsjahr>();
        var rest = Kosten - Abgeschrieben;
        var monate = Jahre * 12;
        var linear = Methode == Abschreibungsart.Linear;
        for (var jahr = UebernommenBis + 1 ?? AngeschafftAm.Year; jahr <= bis; jahr++)
        {
            var abgang = AbgangAm?.Year == jahr;
            var vorher = (jahr - AngeschafftAm.Year) * 12 - (AngeschafftAm.Month - 1);
            // Monate dieses Jahres: ab dem Monat der Anschaffung (§ 7 Abs. 1 Satz 4 EStG) und bis einschließlich des Monats, in dem das Gut ausscheidet.
            var gesamt = vorher + (abgang ? AbgangAm!.Value.Month : 12);
            vorher = Math.Max(0, vorher);
            var anteil = gesamt - vorher;

            var afa = Geldbetrag.Null;
            switch (Methode)
            {
                case Abschreibungsart.Linear or Abschreibungsart.Degressiv when gesamt >= monate:
                    afa = rest;
                    break;
                case Abschreibungsart.Linear or Abschreibungsart.Degressiv:
                    // Bei gleichen Beträgen zählt der Unterschied der bis dahin erreichten Summen, damit sich Rundungen nicht aufaddieren.
                    var gleich = Methode == Abschreibungsart.Linear
                        ? Geldbetrag.AusEuro(Kosten.Euro * gesamt / monate) - Geldbetrag.AusEuro(Kosten.Euro * vorher / monate)
                        : Geldbetrag.AusEuro(rest.Euro * anteil / (monate - vorher));
                    var fallend = Geldbetrag.AusEuro(rest.Euro * Prozent / 100m * anteil / 12m);
                    // § 7 Abs. 3 EStG: Der Übergang ist endgültig. Danach bleibt der gleiche Betrag je Monat von selbst mindestens so hoch wie der fallende.
                    linear |= gleich.Cent >= fallend.Cent;
                    afa = linear ? gleich : fallend;
                    break;
                case Abschreibungsart.Sammelposten:
                    // Der Abgang ändert nichts, § 6 Abs. 2a Satz 3 EStG.
                    abgang = false;
                    var nummer = jahr - AngeschafftAm.Year + 1;
                    afa = nummer >= 5 ? rest : Geldbetrag.AusEuro(Kosten.Euro * nummer / 5m) - Geldbetrag.AusEuro(Kosten.Euro * (nummer - 1) / 5m);
                    break;
                case Abschreibungsart.Sofort:
                    afa = rest;
                    break;
            }
            if (afa.Cent > rest.Cent) afa = rest;
            var danach = rest - afa;
            plan.Add(new(jahr, rest, afa, abgang ? danach : Geldbetrag.Null, abgang ? Geldbetrag.Null : danach));
            rest = danach;
            if (abgang || (rest.Cent == 0 && Methode != Abschreibungsart.Keine)) break;
        }
        return plan;
    }

    /// <summary>Buchwert am Ende eines Jahres.</summary>
    public Geldbetrag Buchwert(int jahr)
    {
        if (jahr < AngeschafftAm.Year) return Geldbetrag.Null;
        if (jahr <= UebernommenBis) return Kosten - Abgeschrieben;
        return Plan(jahr) is [.., var letztes] ? letztes.Buchwert : Geldbetrag.Null;
    }
}
