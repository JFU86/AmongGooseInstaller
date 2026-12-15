using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Net;

/// <summary>
/// GitHub does not hand out one of the two text files (<c>mods.json</c>, <c>launcher.json</c>): answer 403, 404 or
/// 429, or a notice page (<c>text/html</c>) instead of the file. Not a network error; the file is currently not there
/// (e.g. not yet created in the repo). The operator fixes it by placing it under <c>feed/</c>.
/// </summary>
public sealed class FeedRefusedException(string reason, Exception? inner = null)
    : PlainException(Strings.Download_FeedRefused, reason, inner)
{
    /// <summary>The reason for details and log, e.g. "Response 404 (Not Found)" (translated).</summary>
    public string Reason { get; } = reason;
}
