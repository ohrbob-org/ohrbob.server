using MongoDB.Driver;
using Ohrbob.Api.Configuration;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Services;

/// <summary>
/// Stores the portrait catalogue the web frontend publishes at startup. The
/// player reads the same document so both sides resolve the same portraits.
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

    /// <summary>Replaces the catalogue; returns the normalized (safe, sorted) list.</summary>
    public async Task<string[]> ReplaceAsync(IEnumerable<string>? portraits)
    {
        var normalized = ProfilePortraits.Normalize(portraits).ToArray();
        var document = new PortraitCatalogue
        {
            Portraits = normalized,
            UpdatedAt = DateTime.UtcNow
        };

        await _collection.ReplaceOneAsync(
            c => c.Id == PortraitCatalogue.DocumentId,
            document,
            new ReplaceOptions { IsUpsert = true });

        return normalized;
    }
}
