namespace Mailozaurr;

/// <summary>Microsoft 365 cloud a tenant belongs to. The names are the ones Connect-MgGraph uses.</summary>
public enum MicrosoftCloud {
    /// <summary>The worldwide cloud. Also right for US Government GCC tenants.</summary>
    Global = 0,
    /// <summary>US Government GCC High (L4).</summary>
    USGov = 1,
    /// <summary>US Government DoD (L5).</summary>
    USGovDoD = 2,
    /// <summary>China, operated by 21Vianet.</summary>
    China = 3
}
