using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Buchhaltung.Architektur.Tests;

/// <summary>Prüft die Schichten aus docs/Projektauftrag.md, Abschnitt 4, direkt an den Projektdateien.</summary>
public class SchichtenTests
{
    private static readonly string[] Alle = ["Domain", "Application", "Infrastructure", "Security", "Storage", "Presentation"];

    private static readonly Dictionary<string, string[]> Erlaubt = new()
    {
        ["Domain"] = [],
        ["Application"] = ["Domain"],
        ["Infrastructure"] = ["Application"],
        ["Security"] = ["Application"],
        ["Storage"] = ["Application"],
        ["Presentation"] = ["Application"],
        ["App.Windows"] = Alle,
        ["App.Android"] = Alle,
    };

    [Fact]
    public void JedesProjektVerweistNurAufErlaubteSchichten()
    {
        var verstoesse = Projekte().SelectMany(p => Verstoesse(p.Name, p.Inhalt)).ToList();
        Assert.True(verstoesse.Count == 0, string.Join(Environment.NewLine, verstoesse));
    }

    [Fact]
    public void AlleProjekteSindErfasst() => Assert.Equal(Erlaubt.Keys.Order(), Projekte().Select(p => p.Name).Order());

    [Fact]
    public void DomainKommtOhneFremdpaketeAus() =>
        Assert.Empty(Projekte().Single(p => p.Name == "Domain").Inhalt.Descendants("PackageReference"));

    [Fact]
    public void VerbotenerVerweisWirdErkannt()
    {
        var falsch = XDocument.Parse("""<Project><ItemGroup><ProjectReference Include="../Storage/Storage.csproj" /></ItemGroup></Project>""");
        Assert.Equal("Presentation darf nicht auf Storage verweisen.", Assert.Single(Verstoesse("Presentation", falsch)));
    }

    private static IEnumerable<string> Verstoesse(string name, XDocument projekt) =>
        projekt.Descendants("ProjectReference")
            .Select(v => Path.GetFileNameWithoutExtension(((string)v.Attribute("Include")!).Replace('\\', '/')))
            .Where(ziel => !Erlaubt.GetValueOrDefault(name, []).Contains(ziel))
            .Select(ziel => $"{name} darf nicht auf {ziel} verweisen.");

    private static List<(string Name, XDocument Inhalt)> Projekte([CallerFilePath] string hier = "") =>
        [.. Directory.GetFiles(Path.Combine(Path.GetDirectoryName(hier)!, "../../src"), "*.csproj", SearchOption.AllDirectories)
            .Select(pfad => (Path.GetFileNameWithoutExtension(pfad), XDocument.Load(pfad)))];
}
