using System.Buffers.Binary;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Teams H.264 buffers must be Annex-B elementary stream (NAL types 7/8/5/1, 3- or 4-byte start codes).
/// Media Foundation may emit length-prefixed AVC; convert before IVideoSocket.Send.
/// </summary>
internal static class H264AnnexB
{
    public static byte[] ToAnnexB(byte[] data)
    {
        if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && (data[2] == 1 || data[2] == 0 && data[3] == 1))
        {
            return data;
        }

        var output = new List<byte>(data.Length + 16);
        var offset = 0;
        while (offset + 4 <= data.Length)
        {
            var naluLength = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset));
            offset += 4;
            if (naluLength <= 0 || offset + naluLength > data.Length)
            {
                break;
            }

            output.Add(0);
            output.Add(0);
            output.Add(0);
            output.Add(1);
            output.AddRange(data.AsSpan(offset, naluLength).ToArray());
            offset += naluLength;
        }

        return output.Count == 0 ? data : output.ToArray();
    }

    public static bool ContainsStartCode(ReadOnlySpan<byte> annexB)
        => annexB.Length >= 4 && annexB[0] == 0 && annexB[1] == 0 && (annexB[2] == 1 || annexB[2] == 0 && annexB[3] == 1);

    public static bool ContainsIdr(ReadOnlySpan<byte> annexB)
    {
        for (var i = 0; i < annexB.Length - 4; i++)
        {
            var start = annexB[i] == 0 && annexB[i + 1] == 0 && annexB[i + 2] == 1
                ? i + 3
                : annexB[i] == 0 && annexB[i + 1] == 0 && annexB[i + 2] == 0 && annexB[i + 3] == 1
                    ? i + 4
                    : -1;
            if (start < 0 || start >= annexB.Length)
            {
                continue;
            }

            var nalType = annexB[start] & 0x1F;
            if (nalType == 5)
            {
                return true;
            }
        }

        return false;
    }
}
