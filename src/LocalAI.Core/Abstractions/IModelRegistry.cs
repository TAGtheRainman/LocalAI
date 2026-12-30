using LocalAI.Core.Models;

namespace LocalAI.Core.Abstractions;

public interface IModelRegistry
{
    string Name { get; }
    Task<IReadOnlyList<CatalogModel>> SearchAsync(string? query, string? purpose, CancellationToken ct = default);
}
