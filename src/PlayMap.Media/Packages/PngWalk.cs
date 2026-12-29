using System.Buffers.Binary;

namespace PlayMap.Media.Packages;

/// <summary>Looks at a PNG as its bytes pass: it is the size its output says, it holds the parts its pixels need and no other (words, a second
/// picture and an animation are parts too), and it ends where the file does. No pixel is decoded.</summary>
internal sealed class PngWalk(int width, int height)
{
    private const int PartHead = 8;
    private const int HeaderLength = 13;
    private const int CheckBytes = 4;

    private static ReadOnlySpan<byte> Mark => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The mark of a PNG, the head of its first part, and that part's first two numbers.</summary>
    private readonly byte[] _head = new byte[8 + PartHead + 8];
    private int _wanted = 8 + PartHead + 8;
    private int _have;
    private long _pass;
    private bool _first = true;
    private bool _ended;
    private bool _refused;

    public void Take(ReadOnlySpan<byte> bytes)
    {
        while (!_refused && !bytes.IsEmpty)
        {
            if (_pass > 0)
            {
                var n = (int)Math.Min(_pass, bytes.Length);
                _pass -= n;
                bytes = bytes[n..];
                continue;
            }
            if (_ended)
            {
                _refused = true;
                return;
            }
            var part = bytes[..Math.Min(_wanted - _have, bytes.Length)];
            part.CopyTo(_head.AsSpan(_have));
            _have += part.Length;
            bytes = bytes[part.Length..];
            if (_have < _wanted)
                return;
            _refused = !(_first ? First() : Next());
            (_first, _have, _wanted) = (false, 0, PartHead);
        }
    }

    /// <summary>Whether all that has passed is such a picture, whole.</summary>
    public bool IsWhole => !_refused && _ended && _pass == 0;

    private bool First()
    {
        _pass = HeaderLength - 8 + CheckBytes;
        return _head.AsSpan(0, 8).SequenceEqual(Mark) && Number(8) == HeaderLength && _head.AsSpan(12, 4).SequenceEqual("IHDR"u8)
            && Number(16) == width && Number(20) == height;
    }

    private bool Next()
    {
        var kind = _head.AsSpan(4, 4);
        _pass = (long)Number(0) + CheckBytes;
        _ended = kind.SequenceEqual("IEND"u8);
        return (_ended && _pass == CheckBytes) || kind.SequenceEqual("IDAT"u8) || kind.SequenceEqual("PLTE"u8) || kind.SequenceEqual("tRNS"u8) || kind.SequenceEqual("sBIT"u8);
    }

    private uint Number(int at) => BinaryPrimitives.ReadUInt32BigEndian(_head.AsSpan(at));
}
