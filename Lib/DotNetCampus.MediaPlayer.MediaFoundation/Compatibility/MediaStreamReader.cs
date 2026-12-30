using System.IO;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

internal static class MediaStreamReader
{
    internal static bool TryReadExactly(Stream stream, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            int count = stream.Read(buffer);
            if (count == 0)
            {
                return false;
            }

            buffer = buffer[count..];
        }

        return true;
    }

    internal static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        if (!TryReadExactly(stream, buffer))
        {
            throw new EndOfStreamException();
        }
    }
}
