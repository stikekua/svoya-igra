using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Dal.Dto;

/// <summary>What an export puts into the game package. PackageId stays the same while the session is away.</summary>
public sealed record AwayExportDto(Guid PackageId, Guid SessionId, string? Name, string Lang, PackageGame Game, string BoardHash);

/// <summary>What one import added or changed; all zero and false when it was imported before.</summary>
public sealed record ImportSummaryDto(int PlayedCells, int Notes, int Patches, int TeamNames, bool Started, bool Finished);
