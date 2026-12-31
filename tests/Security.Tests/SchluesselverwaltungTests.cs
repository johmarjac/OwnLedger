using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Security.Tests;

public class SchluesselverwaltungTests
{
    private const string Passwort = "Grüner Tresor 7";

    // Geringer Aufwand hält die Tests schnell, das Verfahren ist dasselbe.
    private readonly Schluesselverwaltung _verwaltung = new(new Argon2Aufwand(64, 1));

    [Fact]
    public void OeffnetMitPasswortUndWiederherstellung()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        Assert.Equal(neu.Schluessel.Kopie(), _verwaltung.OeffnenMitPasswort(neu.Kopf, Passwort).Kopie());
        Assert.Equal(neu.Schluessel.Kopie(), _verwaltung.OeffnenMitWiederherstellung(neu.Kopf, neu.Wiederherstellungsschluessel).Kopie());
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){8}[0-9A-HJKMNP-TV-Z]{4}$", neu.Wiederherstellungsschluessel);
    }

    [Fact]
    public void RichtigesPasswortOeffnetImmer()
    {
        for (var i = 0; i < 200; i++)
        {
            var neu = _verwaltung.Erstellen(Passwort + i);
            Assert.Equal(neu.Schluessel.Kopie(), _verwaltung.OeffnenMitPasswort(neu.Kopf, Passwort + i).Kopie());
        }
    }

    [Fact]
    public void UmlauteOeffnenUnabhaengigVonDerKodierung()
    {
        var neu = _verwaltung.Erstellen(Passwort.Normalize(System.Text.NormalizationForm.FormC));
        _verwaltung.OeffnenMitPasswort(neu.Kopf, Passwort.Normalize(System.Text.NormalizationForm.FormD)).Dispose();
    }

    [Fact]
    public void FalschesPasswortWirdAbgewiesen()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        Assert.Equal("Das Passwort ist falsch.", Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitPasswort(neu.Kopf, "grüner Tresor 7")).Message);
        var fremd = _verwaltung.Erstellen(Passwort).Wiederherstellungsschluessel;
        Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitWiederherstellung(neu.Kopf, fremd));
    }

    [Fact]
    public void WiederherstellungsschluesselVerzeihtSchreibweiseAberKeineTippfehler()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        var text = neu.Wiederherstellungsschluessel;
        _verwaltung.OeffnenMitWiederherstellung(neu.Kopf, " " + text.ToLowerInvariant().Replace('-', ' ').Replace('0', 'o').Replace('1', 'l')).Dispose();
        var vertippt = (text[0] == 'A' ? 'B' : 'A') + text[1..];
        Assert.Contains("Tippfehler", Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitWiederherstellung(neu.Kopf, vertippt)).Message);
        Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitWiederherstellung(neu.Kopf, ""));
    }

    [Fact]
    public void JedesVeraenderteByteImKopfFaelltAuf()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        for (var i = 0; i < neu.Kopf.Length; i++)
        {
            var kopf = (byte[])neu.Kopf.Clone();
            kopf[i] ^= 1;
            Assert.ThrowsAny<FachlicherFehler>(() => _verwaltung.OeffnenMitPasswort(kopf, Passwort));
        }
        Assert.Throws<KopfBeschaedigtException>(() => _verwaltung.OeffnenMitPasswort(neu.Kopf.AsSpan(0, 50), Passwort));
        Assert.Throws<KopfBeschaedigtException>(() => _verwaltung.OeffnenMitPasswort([], Passwort));
    }

    [Fact]
    public void UeberzogenerAufwandWirdNichtAusgefuehrt()
    {
        var kopf = _verwaltung.Erstellen(Passwort).Kopf;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(kopf.AsSpan(25), int.MaxValue);
        Assert.Throws<KopfBeschaedigtException>(() => _verwaltung.OeffnenMitPasswort(kopf, Passwort));
    }

    [Fact]
    public void PasswortwechselBehaeltDatenschluesselUndWiederherstellung()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        var kopf = _verwaltung.PasswortAendern(neu.Kopf, neu.Schluessel, "Ein ganz neues Passwort");
        Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitPasswort(kopf, Passwort));
        Assert.Equal(neu.Schluessel.Kopie(), _verwaltung.OeffnenMitPasswort(kopf, "Ein ganz neues Passwort").Kopie());
        Assert.Equal(neu.Schluessel.Kopie(), _verwaltung.OeffnenMitWiederherstellung(kopf, neu.Wiederherstellungsschluessel).Kopie());
        Assert.Equal(_verwaltung.TresorId(neu.Kopf), _verwaltung.TresorId(kopf));
        Assert.Throws<KopfBeschaedigtException>(() => _verwaltung.PasswortAendern(neu.Kopf, Datenschluessel.Zufaellig(), "Ein ganz neues Passwort"));
    }

    [Fact]
    public void ErneuerteWiederherstellungErsetztDieAlte()
    {
        var neu = _verwaltung.Erstellen(Passwort);
        var (kopf, schluessel) = _verwaltung.WiederherstellungErneuern(neu.Kopf, neu.Schluessel);
        Assert.Throws<FalscherSchluesselException>(() => _verwaltung.OeffnenMitWiederherstellung(kopf, neu.Wiederherstellungsschluessel));
        _verwaltung.OeffnenMitWiederherstellung(kopf, schluessel).Dispose();
        _verwaltung.OeffnenMitPasswort(kopf, Passwort).Dispose();
    }

    [Theory]
    [InlineData("kurz")]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaa")]
    public void SchwachePasswoerterWerdenAbgelehnt(string passwort) => Assert.Throws<FachlicherFehler>(() => _verwaltung.Erstellen(passwort));

    [Fact]
    public void VerworfenerSchluesselIstUnbrauchbar()
    {
        var schluessel = Datenschluessel.Zufaellig();
        Assert.NotEqual(schluessel.Ableiten("datenbank"), schluessel.Ableiten("beleg"));
        schluessel.Dispose();
        Assert.Throws<ObjectDisposedException>(() => schluessel.Ableiten("datenbank"));
    }

    [Fact]
    public void StandardaufwandFunktioniert()
    {
        var verwaltung = new Schluesselverwaltung(Argon2Aufwand.Standard);
        var neu = verwaltung.Erstellen(Passwort);
        verwaltung.OeffnenMitPasswort(neu.Kopf, Passwort).Dispose();
    }
}
