using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Net;

/// <summary>
/// Downloads files without sign-in and without a second address. Two ways:
/// <see cref="DownloadFileAsync"/> fetches large files (mod ZIPs, launcher EXE) from Google Drive via the file ID, with
/// progress and guard; <see cref="DownloadFeedStringAsync"/> fetches the text files <c>mods.json</c> and
/// <c>launcher.json</c> from GitHub (<see cref="FeedSource"/>).
///
/// Drive-Link: https://drive.usercontent.google.com/download?id=[ID]&amp;export=download&amp;confirm=t
/// "confirm=t" skips the warning page for files over 100 MB. That is not officially
/// documented; if Google returns an HTML page instead, Drive is currently not handing out the file.
/// Answer 403, 404 or 429 and a notice page (<c>text/html</c>) throw <see cref="DriveRefusedException"/> for Drive,
/// <see cref="FeedRefusedException"/> for the text files from GitHub. No network and a stall after 30 s keep their messages (<c>PlainError</c>, <c>DownloadStalledException</c>).
///
/// HttpClient with SocketsHttpHandler, without a time limit (the guard decides),
/// without cookies and without credentials.
///
/// The target file is not deleted on an error or cancel: cleanup is done through
/// the installer's working folder or the update's .part file.
/// </summary>
public sealed partial class FileDownload : IDisposable
{
    /// <summary>After this long without new data (also while connecting) a download counts as stalled.</summary>
    public const int StallSeconds = 30;

    private const int BufferSize = 81920;

    private readonly HttpClient _drive;
    private readonly DownloadTimings _timings;
    private readonly string _driveBase;
    private readonly string _feedBase;

    /// <param name="handler">For tests: own handler instead of SocketsHttpHandler. Is not disposed.</param>
    /// <param name="timings">For tests: shorter guard times.</param>
    /// <param name="driveBase">For tests and the self-test: address instead of <see cref="DriveSource.DownloadBase"/>.</param>
    /// <param name="feedBase">For tests and the self-test: address instead of <see cref="FeedSource.Base"/>.</param>
    public FileDownload(HttpMessageHandler? handler = null, DownloadTimings? timings = null, string? driveBase = null,
                        string? feedBase = null)
    {
        _timings = timings ?? DownloadTimings.Default;
        _driveBase = driveBase ?? DriveSource.DownloadBase;
        _feedBase = feedBase ?? FeedSource.Base;
        _drive = CreateClient(handler);
    }

    /// <summary>For tests: opens the target file (default: create new, overwrite).</summary>
    internal Func<string, Stream> OpenDestination { get; set; } =
        path => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, BufferSize);

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        HttpMessageHandler inner = handler ?? new SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
        };
        return new HttpClient(inner, disposeHandler: handler == null) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _drive.Dispose();

    /// <summary>
    /// Downloads the Drive file <paramref name="driveId"/> (plain ID or share link) to <paramref name="destination"/>.
    /// Cancelling through <paramref name="cancel"/> throws OperationCanceledException.
    /// </summary>
    public void DownloadFile(string? driveId, string destination, Action<DownloadProgress>? progress,
                             CancellationToken cancel = default) =>
        DownloadFileAsync(driveId, destination, progress, cancel).GetAwaiter().GetResult();

    /// <inheritdoc cref="DownloadFile"/>
    public async Task DownloadFileAsync(string? driveId, string destination, Action<DownloadProgress>? progress,
                                        CancellationToken cancel = default)
    {
        string id = RequireId(driveId);
        await DownloadWithProgressAsync(DriveUrl(id, _driveBase), destination, progress, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Small text file from the feed on GitHub (<see cref="FeedSource.ModsJson"/>, <see cref="FeedSource.LauncherJson"/>):
    /// always UTF-8, BOM removed. Timeout after 100 s for the whole fetch (WebClient: 100 s until the answer,
    /// then per read); it counts as a network error as there. If GitHub refuses the file, <see cref="FeedRefusedException"/> is thrown.
    /// </summary>
    public async Task<string> DownloadFeedStringAsync(string file, CancellationToken cancel = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TextTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, FeedSource.Url(_feedBase, file));
            using HttpResponseMessage response = await ReadAsync(() => _drive.SendAsync(request, timeout.Token)).ConfigureAwait(false);
            ThrowIfRefused(response, feed: true);
            byte[] bytes = await ReadAsync(() => response.Content.ReadAsByteArrayAsync(timeout.Token)).ConfigureAwait(false);
            int skip = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            return Encoding.UTF8.GetString(bytes, skip, bytes.Length - skip);
        }
        catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException(Strings.Download_Timeout, ex);
        }
    }

    /// <summary>
    /// Requests a Drive file without loading it completely: check the answer (as when loading, also 403/404/429 and
    /// notice page), read the size and the first <paramref name="headBytes"/> bytes, then abort. For
    /// <c>--check-sources</c>: checks exactly the way of the download without transferring 800 MB.
    /// </summary>
    public Task<DriveProbe> ProbeAsync(string? driveId, int headBytes = 16, CancellationToken cancel = default) =>
        ProbeUrlAsync(DriveUrl(RequireId(driveId), _driveBase), feed: false, headBytes, cancel);

    /// <summary>Like <see cref="ProbeAsync"/>, for one of the two text files from the feed on GitHub.</summary>
    public Task<DriveProbe> ProbeFeedAsync(string file, int headBytes = 16, CancellationToken cancel = default) =>
        ProbeUrlAsync(FeedSource.Url(_feedBase, file), feed: true, headBytes, cancel);

    private async Task<DriveProbe> ProbeUrlAsync(string url, bool feed, int headBytes, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TextTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using HttpResponseMessage response = await ReadAsync(
                () => _drive.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)).ConfigureAwait(false);
            ThrowIfRefused(response, feed);
            await using Stream body = await ReadAsync(() => response.Content.ReadAsStreamAsync(timeout.Token)).ConfigureAwait(false);
            byte[] head = new byte[headBytes];
            int read = 0;
            while (read < head.Length)
            {
                int count = await ReadAsync(() => body.ReadAsync(head.AsMemory(read), timeout.Token).AsTask()).ConfigureAwait(false);
                if (count == 0) break;
                read += count;
            }
            return new DriveProbe(response.Content.Headers.ContentLength ?? -1,
                                  response.Content.Headers.ContentType?.MediaType ?? "", head[..read]);
        }
        catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException(Strings.Download_Timeout, ex);
        }
    }

    /// <summary>How long a text file may take (WebClient: 100 s).</summary>
    internal TimeSpan TextTimeout { get; set; } = TimeSpan.FromSeconds(100);

    private static string RequireId(string? driveId) =>
        ParseDriveId(driveId) ?? throw new DriveRefusedException(string.Format(Strings.Download_NoDriveId, driveId));

    /// <summary>
    /// Checks the answer from Drive or GitHub: 403, 404 and 429 as well as a notice page (<c>text/html</c>) mean
    /// "does not hand out the file" (<see cref="DriveRefusedException"/>, for the text files <see cref="FeedRefusedException"/>);
    /// other error statuses are errors of the server or the network (HttpRequestException with status, 5xx get the
    /// advice "try again later", see <c>PlainError</c>).
    /// </summary>
    private static void ThrowIfRefused(HttpResponseMessage response, bool feed = false)
    {
        int code = (int)response.StatusCode;
        if (code is 403 or 404 or 429)
            throw Refused(string.Format(Strings.Download_Refused_Status, code.ToString(CultureInfo.InvariantCulture), response.ReasonPhrase), feed);
        ThrowOnError(response);
        string type = response.Content.Headers.ContentType?.MediaType ?? "";
        if (type.Equals("text/html", StringComparison.OrdinalIgnoreCase))
            throw Refused(Strings.Download_Refused_NoticePage, feed);
    }

    private static PlainException Refused(string reason, bool feed) =>
        feed ? new FeedRefusedException(reason) : new DriveRefusedException(reason);

    /// <summary>
    /// Error status as an exception like WebClient (EnsureSuccessStatusCode). Text in the German
    /// style of a WebException, the reason comes from the server.
    /// </summary>
    private static void ThrowOnError(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        throw new HttpRequestException(
            string.Format(Strings.Download_ServerError, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), response.ReasonPhrase),
            null, response.StatusCode);
    }

    /// <summary>
    /// Downloads a file and reports the state at most four times per second. If <see cref="DownloadTimings.StallAfter"/>
    /// long no data comes (also while connecting), it is aborted (DownloadStalledException). An answer that
    /// Drive does not hand out (<see cref="ThrowIfRefused"/>) ends before the target file is created.
    /// </summary>
    private async Task DownloadWithProgressAsync(string url, string destination, Action<DownloadProgress>? progress,
                                                 CancellationToken cancel)
    {
        var gate = new object();
        var samples = new Queue<KeyValuePair<DateTime, long>>();   // state of the last seconds for the speed
        long received = 0, total = -1;
        DateTime lastData = DateTime.UtcNow, lastReport = DateTime.MinValue;
        bool stalled = false;
        bool done = false;   // download finished: discard late messages of the guard

        DownloadProgress Snapshot(int idle)
        {
            double speed = 0;
            if (samples.Count > 1)
            {
                var first = samples.Peek();
                double secs = (DateTime.UtcNow - first.Key).TotalSeconds;
                if (secs > 0.5) speed = (received - first.Value) / secs;
            }
            return new DownloadProgress(received, total, speed, idle);
        }

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);

        // Guard: shows a stall and aborts after StallAfter (also applies to connecting)
        void Watch(object? _)
        {
            bool cancelNow = false;
            lock (gate)
            {
                if (done) return;
                TimeSpan idle = DateTime.UtcNow - lastData;
                if (idle >= _timings.StallAfter && !stalled) { stalled = true; cancelNow = true; }
                else if (idle >= _timings.HintAfter && !stalled && progress != null) progress(Snapshot((int)idle.TotalSeconds));
            }
            if (cancelNow) { try { stall.Cancel(); } catch (ObjectDisposedException) { } }
        }

        Stream? file = null;
        using (new Timer(Watch, null, _timings.Tick, _timings.Tick))
        {
            try
            {
                cancel.ThrowIfCancellationRequested();
                using var request = new HttpRequestMessage(HttpMethod.Get, url);

                using HttpResponseMessage response = await ReadAsync(
                    () => _drive.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token)).ConfigureAwait(false);
                ThrowIfRefused(response);

                lock (gate) total = response.Content.Headers.ContentLength ?? -1;

                Stream body = await ReadAsync(() => response.Content.ReadAsStreamAsync(stall.Token)).ConfigureAwait(false);
                await using var bodyScope = body.ConfigureAwait(false);
                file = OpenDestination(destination);
                byte[] buffer = new byte[BufferSize];
                while (true)
                {
                    int count = await ReadAsync(() => body.ReadAsync(buffer, stall.Token).AsTask()).ConfigureAwait(false);
                    if (count == 0) break;
                    // Write errors (disk full, file locked) stay IOException and are not interpreted as network errors
                    await file.WriteAsync(buffer.AsMemory(0, count), cancel).ConfigureAwait(false);

                    lock (gate)
                    {
                        if (done) break;
                        DateTime now = DateTime.UtcNow;
                        received += count;
                        lastData = now;
                        samples.Enqueue(new KeyValuePair<DateTime, long>(now, received));
                        while (samples.Count > 2 && (now - samples.Peek().Key).TotalSeconds > 4) samples.Dequeue();
                        if (progress != null && (now - lastReport >= _timings.ReportEvery || received == total))
                        {
                            lastReport = now;
                            progress(Snapshot(0));
                        }
                    }
                }
                await file.FlushAsync(cancel).ConfigureAwait(false);
                await file.DisposeAsync().ConfigureAwait(false);
                file = null;
            }
            catch (OperationCanceledException ex)
            {
                Close(ref file);
                cancel.ThrowIfCancellationRequested();
                bool wasStalled;
                DownloadProgress at;
                lock (gate) { wasStalled = stalled; at = Snapshot(_timings.StallSeconds); }
                if (wasStalled) throw new DownloadStalledException(at, _timings.StallSeconds, ex);
                throw;
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // Cancelling can also arrive as a network error: still a cancel, not an error
                Close(ref file);
                cancel.ThrowIfCancellationRequested();
                throw;
            }
            catch (Exception ex) when (stalled)
            {
                // The guard cut the connection; that can also arrive as a read error
                Close(ref file);
                DownloadProgress at;
                lock (gate) at = Snapshot(_timings.StallSeconds);
                throw new DownloadStalledException(at, _timings.StallSeconds, ex);
            }
            catch (Exception)
            {
                Close(ref file);
                throw;
            }
            finally
            {
                lock (gate) done = true;
            }
        }
    }

    /// <summary>
    /// Reading from the network: IOException (connection dropped) becomes HttpRequestException so that PlainError recognizes it
    /// as a network error. Write errors do not pass through here.
    /// </summary>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            throw new HttpRequestException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Closes the partly written file and leaves it in place. Cleanup is up to
    /// the caller (working folder, .part).
    /// </summary>
    private static void Close(ref Stream? file)
    {
        try { file?.Dispose(); } catch (IOException) { }
        file = null;
    }

    // ── Details for players (formats in PlayerFormat) ─────────────────────────────────────────────────────

    /// <summary>"640 MB", "1,4 GB", "850 KB".</summary>
    public static string Size(long bytes) => PlayerFormat.DownloadSize(bytes);

    /// <summary>"12 MB/s", "2,5 MB/s", "850 KB/s".</summary>
    public static string Speed(double bytesPerSecond) => PlayerFormat.Speed(bytesPerSecond);

    /// <summary>Remaining time, roughly rounded.</summary>
    public static string Remaining(double seconds) => PlayerFormat.Remaining(seconds);

    /// <summary>
    /// Takes a plain ID or a Drive link (…/file/d/[ID]/…, …?id=[ID]…) and returns the ID,
    /// null for an empty or unusable value.
    /// </summary>
    public static string? ParseDriveId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        var m = DrivePathId().Match(value);
        if (!m.Success) m = DriveQueryId().Match(value);
        if (m.Success) return m.Groups[1].Value;
        return DriveBareId().IsMatch(value) ? value : null;
    }

    public static string DriveUrl(string driveId) => DriveUrl(driveId, DriveSource.DownloadBase);

    private static string DriveUrl(string driveId, string driveBase) =>
        $"{driveBase}?id={Uri.EscapeDataString(driveId)}&export=download&confirm=t";

    [GeneratedRegex("/d/([A-Za-z0-9_-]{10,})")]
    private static partial Regex DrivePathId();

    [GeneratedRegex("[?&]id=([A-Za-z0-9_-]{10,})")]
    private static partial Regex DriveQueryId();

    [GeneratedRegex("^[A-Za-z0-9_-]{10,}$")]
    private static partial Regex DriveBareId();
}
