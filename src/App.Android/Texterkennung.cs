using System.Runtime.InteropServices;

namespace OwnLedger.App.Android;

/// <summary>Schmaler Zugang zur C-Schnittstelle von Tesseract. Das Sprachmodell liegt in der App, nichts wird geladen oder gesendet.</summary>
internal static partial class Texterkennung
{
    private const string Bibliothek = "tesseract";
    private const int NurNeuronal = 1;

    private static readonly Lazy<byte[]> Modell = new(() =>
    {
        using var quelle = global::Android.App.Application.Context.Assets!.Open("deu.traineddata");
        using var ziel = new MemoryStream();
        quelle.CopyTo(ziel);
        return ziel.ToArray();
    });

    /// <param name="punkte">Vier Byte je Bildpunkt in der Reihenfolge Rot, Grün, Blau, Deckkraft.</param>
    public static string? Lesen(byte[] punkte, int breite, int hoehe)
    {
        var t = TessBaseAPICreate();
        try
        {
            var modell = Modell.Value;
            if (TessBaseAPIInit5(t, modell, modell.Length, "deu", NurNeuronal, 0, 0, 0, 0, 0, 0) != 0) return null;
            TessBaseAPISetImage(t, punkte, breite, hoehe, 4, breite * 4);
            var text = TessBaseAPIGetUTF8Text(t);
            if (text == 0) return null;
            try { return Marshal.PtrToStringUTF8(text); }
            finally { TessDeleteText(text); }
        }
        finally { TessBaseAPIDelete(t); }
    }

    [LibraryImport(Bibliothek)] private static partial nint TessBaseAPICreate();
    [LibraryImport(Bibliothek)] private static partial void TessBaseAPIDelete(nint t);
    [LibraryImport(Bibliothek, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int TessBaseAPIInit5(nint t, byte[] daten, int groesse, string sprache, int verfahren, nint dateien, int dateienAnzahl, nint namen, nint werte, nuint anzahl, int nurUnkritische);
    [LibraryImport(Bibliothek)] private static partial void TessBaseAPISetImage(nint t, byte[] punkte, int breite, int hoehe, int byteJePunkt, int byteJeZeile);
    [LibraryImport(Bibliothek)] private static partial nint TessBaseAPIGetUTF8Text(nint t);
    [LibraryImport(Bibliothek)] private static partial void TessDeleteText(nint text);
}
