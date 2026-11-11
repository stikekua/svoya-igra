using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Dal.Services;

/// <summary>
/// An away game: the session goes out as a package and is frozen at home; what the away game wrote comes back
/// as a journal and is imported. Away wins in everything, because nothing could change at home meanwhile.
/// </summary>
public interface IAwayService
{
    /// <summary>
    /// Freezes the session for an away game and returns what the package carries. Refused with check errors or
    /// after the game started here. A second call while away returns the same package.
    /// </summary>
    Task<AwayExportDto> GoAwayAsync(Guid sessionId);

    /// <summary>Unfreezes the session; its package can no longer be imported. Refused once anything was imported.</summary>
    Task CancelAwayAsync(Guid sessionId);

    /// <summary>
    /// Writes the away journal into the session in one transaction: start, finish, played cells, text patches, notes,
    /// team names. Refused (nothing written) for an unknown session, another or a cancelled package, or a changed board.
    /// Importing the same or a later snapshot again adds nothing twice.
    /// </summary>
    Task<ImportSummaryDto> ImportAsync(ResultsManifest manifest, AwayJournal journal);
}
