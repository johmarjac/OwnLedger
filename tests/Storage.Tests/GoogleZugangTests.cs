using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.Tests;

public class GoogleZugangTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void OhneClientschluesselWirdGoogleDriveNichtAngeboten(string? geheimnis) => Assert.Equal("", GoogleZugang.Aus(geheimnis).ClientId);

    [Fact]
    public void MitClientschluesselIstDieAppRegistriert()
    {
        var zugang = GoogleZugang.Aus("probe");
        Assert.EndsWith(".apps.googleusercontent.com", zugang.ClientId);
        Assert.Equal("probe", zugang.Geheimnis);
    }
}
