namespace Ohrbob.Server.Shared.Requests;

/// <summary>Portrait file names published by the web frontend.</summary>
public class PortraitCatalogueRequest
{
    public string[] Portraits { get; set; } = System.Array.Empty<string>();
}

/// <summary>The catalogue as stored after normalization.</summary>
public class PortraitCatalogueResponse
{
    public PortraitCatalogueResponse()
    {
    }

    public PortraitCatalogueResponse(string[] portraits)
    {
        Portraits = portraits;
    }

    public string[] Portraits { get; set; } = System.Array.Empty<string>();
}
