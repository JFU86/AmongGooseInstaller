using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Net;

/// <summary>State of a download: loaded, total (-1 = unknown), speed and seconds without data.</summary>
public sealed class DownloadProgress(long received, long total, double bytesPerSecond, int idleSeconds)
{
    public long Received { get; } = received;
    public long Total { get; } = total;
    public double BytesPerSecond { get; } = bytesPerSecond;
    public int IdleSeconds { get; } = idleSeconds;

    /// <summary>Share in percent, -1 if the size is unknown.</summary>
    public int Percent => Total > 0 ? (int)Math.Min(100, Received * 100 / Total) : -1;

    /// <summary>Line for players, e.g. "640 MB of 1.4 GB · 12 MB/s · about 1 minute left" (translated).</summary>
    public string Describe()
    {
        string size = Total > 0
            ? string.Format(Strings.Download_Size_OfTotal, PlayerFormat.DownloadSize(Received), PlayerFormat.DownloadSize(Total))
            : string.Format(Strings.Download_Size_Received, PlayerFormat.DownloadSize(Received));
        if (IdleSeconds >= 5) return string.Format(Strings.Download_NoData, size, IdleSeconds.ToString(PlayerFormat.Numbers));
        if (BytesPerSecond < 1) return size;
        string text = string.Format(Strings.Download_Join, size, PlayerFormat.Speed(BytesPerSecond));
        if (Total > 0 && Received < Total) text = string.Format(Strings.Download_Join, text, PlayerFormat.Remaining((Total - Received) / BytesPerSecond));
        return text;
    }
}

/// <summary>The download made no progress without data for a while.</summary>
public sealed class DownloadStalledException(DownloadProgress at, int stallSeconds, Exception? inner)
    : PlainException(Strings.Download_Stalled,
                     at.Total > 0
                         ? string.Format(Strings.Download_Stalled_DetailsOf, stallSeconds.ToString(PlayerFormat.Numbers), PlayerFormat.DownloadSize(at.Received), PlayerFormat.DownloadSize(at.Total))
                         : string.Format(Strings.Download_Stalled_Details, stallSeconds.ToString(PlayerFormat.Numbers), PlayerFormat.DownloadSize(at.Received)), inner)
{
    public DownloadStalledException(DownloadProgress at, Exception? inner) : this(at, DownloadTimings.Default.StallSeconds, inner)
    {
    }
}

/// <summary>
/// Times of the download guard. Fixed: tick 1 s, notice after 5 s without data, abort after 30 s,
/// progress at most every 250 ms. Tests set shorter times.
/// </summary>
public sealed record DownloadTimings(TimeSpan Tick, TimeSpan HintAfter, TimeSpan StallAfter, TimeSpan ReportEvery)
{
    public static DownloadTimings Default { get; } =
        new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(250));

    /// <summary>Whole seconds until the abort, for the text in the details.</summary>
    public int StallSeconds => (int)StallAfter.TotalSeconds;
}

/// <summary>Answer from Drive to a request without a full download (<see cref="FileDownload.ProbeAsync"/>).</summary>
/// <param name="Length">Size according to the answer, -1 if unknown.</param>
/// <param name="ContentType">Media type of the answer, empty if none came.</param>
/// <param name="Head">The first bytes of the file.</param>
public sealed record DriveProbe(long Length, string ContentType, byte[] Head);
