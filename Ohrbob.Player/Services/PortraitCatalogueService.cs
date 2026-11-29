using MongoDB.Driver;
using Ohrbob.Player.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Player.Services;

/// <summary>
/// Reads the portrait catalogue the web frontend publishes. The player only
/// needs it to derive a portrait for profiles that have not picked one (and to
/// ignore picks whose file disappeared).
/// </summary>
public class PortraitCatalogueService
{
    private readonly IMongoCollection<PortraitCatalogue> _collection;

    public PortraitCatalogueService(MongoDbContext dbContext)
    {
        _collection = dbContext.GetCollection<PortraitCatalogue>("PortraitCatalogueCollection");
    }

    public async Task<string[]> GetAsync()
    {
        var catalogue = await _collection
            .Find(c => c.Id == PortraitCatalogue.DocumentId)
            .FirstOrDefaultAsync();

        return catalogue?.Portraits ?? Array.Empty<string>();
    }
}
