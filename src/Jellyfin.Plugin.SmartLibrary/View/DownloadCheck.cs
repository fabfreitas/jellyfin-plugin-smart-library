namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>
/// Recognizes paused downloads. Download programs usually reserve the full size first, and the parts that are
/// still missing read as zeros, which compressed video does not contain in long runs.
/// </summary>
public static class DownloadCheck
{
    private const int Samples = 32;
    private const int SampleSize = 4096;

    // A finished file may hold one block of padding.
    private const int MaxEmptySamples = 1;

    public static bool IsIncomplete(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            if (file.Length == 0)
            {
                return true;
            }

            var buffer = new byte[SampleSize];
            var last = Math.Max(0, file.Length - SampleSize);
            var empty = 0;
            for (var i = 0; i < Samples; i++)
            {
                file.Position = last / (Samples - 1) * i;
                var read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                if (!buffer.AsSpan(0, read).ContainsAnyExcept((byte)0) && (i == 0 || ++empty > MaxEmptySamples))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // One unreadable file must not hold anything back; the server reports it when it reads the video.
            return false;
        }
    }
}
