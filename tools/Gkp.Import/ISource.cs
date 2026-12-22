namespace Gkp.Import;

/// <summary>
/// The places of a source in one area. Everything is read from the source before anything is delivered, so that
/// the transaction in PostgreSQL does not last as long as the download.
/// </summary>
internal interface ISource : IDisposable
{
    /// <summary>The key of the source in the catalog.</summary>
    string Key { get; }

    /// <summary>The version of the data, not the time of the import.</summary>
    string Release { get; }

    IEnumerable<SourceRecord> Read();

    /// <summary>What was left out and why. Known after <see cref="Read"/>.</summary>
    IEnumerable<string> Report();
}
