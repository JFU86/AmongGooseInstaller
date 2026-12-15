using AmongGooseInstaller.Core.Text;

namespace AmongGooseInstaller.Core.Net;

/// <summary>
/// Google Drive does not hand out a file: answer 403, 404 or 429, or a notice page (<c>text/html</c>)
/// instead of the file. Not a network error and not a stall; the file is there but is currently not
/// delivered (quota, block, wrong ID). The operator fixes it by uploading a copy and entering the new ID
/// (README).
/// </summary>
public sealed class DriveRefusedException(string reason, Exception? inner = null)
    : PlainException(Strings.Download_DriveRefused, reason, inner)
{
    /// <summary>The reason for details and log, e.g. "Response 403 (Forbidden)" or "Notice page instead of the file" (translated).</summary>
    public string Reason { get; } = reason;
}
