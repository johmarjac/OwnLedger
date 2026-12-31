using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Security;

/// <summary>Schlüsselverwaltung und Verschlüsselung (ab Paket 1.3).</summary>
public static class Dienste
{
    public static IServiceCollection AddSecurity(this IServiceCollection dienste)
    {
        return dienste;
    }
}
