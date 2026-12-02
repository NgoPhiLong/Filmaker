using System.Buffers.Binary;

namespace LongAnimation.Core.PowerPoint;

public static class PowerPointVideoFile
{
    public static void Validate(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[16];
        var hasType = false;
        var hasMedia = false;
        var hasMovie = false;
        var count = 0;
        while (stream.Position < stream.Length)
        {
            if (++count > 10_000 || stream.Length - stream.Position < 8)
                throw new InvalidDataException("File MP4 do PowerPoint tạo không hoàn chỉnh.");
            var start = stream.Position;
            stream.ReadExactly(header[..8]);
            var length = (ulong)BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            var type = header[4..8];
            var headerSize = 8UL;
            if (length == 1)
            {
                if (stream.Length - stream.Position < 8)
                    throw new InvalidDataException("File MP4 do PowerPoint tạo không hoàn chỉnh.");
                stream.ReadExactly(header[8..16]);
                length = BinaryPrimitives.ReadUInt64BigEndian(header[8..16]);
                headerSize = 16;
            }
            else if (length == 0)
            {
                length = (ulong)(stream.Length - start);
            }

            if (length < headerSize || length > (ulong)(stream.Length - start))
                throw new InvalidDataException("File MP4 do PowerPoint tạo không hoàn chỉnh.");
            if (type.SequenceEqual("ftyp"u8)) hasType = length > headerSize;
            if (type.SequenceEqual("mdat"u8)) hasMedia |= length > headerSize;
            if (type.SequenceEqual("moov"u8)) hasMovie = length > headerSize;
            stream.Position = start + (long)length;
        }

        if (!hasType || !hasMedia || !hasMovie)
            throw new InvalidDataException("File MP4 do PowerPoint tạo thiếu dữ liệu video.");
    }
}
