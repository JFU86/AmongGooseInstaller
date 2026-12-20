using System.Net;
using System.Net.Sockets;

namespace AmongGooseInstaller.Core.Text;

/// <summary>
/// Error with a text written for players: what happened and what one can do,
/// without paths or technical terms. Technical details (paths, cause) are in <see cref="Details"/>
/// and appear only under "Details anzeigen".
/// </summary>
public class PlainException(string message, string? details = null, Exception? inner = null) : Exception(message, inner)
{
    public string? Details { get; } = details;
}

/// <summary>Translates exceptions into advice in everyday language and into details to pass on.</summary>
public static class PlainError
{
    /// <summary>Where to turn when the launcher does not help further: the problem report contains the log.</summary>
    public static string Report => Strings.PlainError_Report;

    public static string Fallback => Strings.PlainError_Fallback;

    public static string Network => Strings.PlainError_Network;

    /// <summary>Answer 5xx: the server has a problem, not the internet connection.</summary>
    public static string ServerTrouble => Strings.PlainError_ServerTrouble;

    /// <summary>What the player can do, in everyday language.</summary>
    public static string Advice(Exception ex)
    {
        if (ex is PlainException) return ex.Message;
        if (ex is AggregateException agg && agg.InnerExceptions.Count == 1) return Advice(agg.InnerExceptions[0]);

        // HttpClient throws HttpRequestException; read errors
        // and timeouts are translated there by FileDownload. Write errors stay IOException.
        if (Chain(ex).Any(e => e is HttpRequestException { StatusCode: >= HttpStatusCode.InternalServerError }))
            return ServerTrouble;
        if (Chain(ex).Any(e => e is WebException or SocketException or HttpRequestException or TimeoutException))
            return Network;
        if (ex is InvalidDataException)
            return Strings.PlainError_Incomplete;
        if (ex is UnauthorizedAccessException)
            return OperatingSystem.IsWindows() ? Strings.PlainError_AccessDenied : Strings.PlainError_AccessDenied_Linux;
        if (ex is IOException io)
        {
            int code = io.HResult & 0xFFFF;
            if (code == 0x70 || code == 0x27) return Strings.PlainError_DiskFull;
            if (code == 0x20 || code == 0x21) return Strings.PlainError_FileInUse;
            if (ex is FileNotFoundException or DirectoryNotFoundException)
                return Strings.PlainError_FileMissing;
        }
        return Fallback;
    }

    /// <summary>Technical details: own details, otherwise the messages of the causes.</summary>
    public static string? Details(Exception ex)
    {
        if (ex is PlainException plain)
        {
            string? inner = plain.InnerException == null ? null : Details(plain.InnerException);
            if (string.IsNullOrWhiteSpace(plain.Details)) return inner;
            return string.IsNullOrWhiteSpace(inner) ? plain.Details : plain.Details + "\n" + inner;
        }
        return string.Join("\n", Chain(ex).Select(e => e.Message).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct());
    }

    private static IEnumerable<Exception> Chain(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException) yield return e;
    }
}
