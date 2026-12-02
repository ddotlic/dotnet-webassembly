using System;
using System.IO;
using System.Text;

namespace WebAssembly;

internal sealed class Reader : IDisposable
{
    // Names have to be well-formed UTF-8, so decoding throws instead of substituting replacement characters.
    private readonly UTF8Encoding utf8 = new(false, true);
    private BinaryReader? reader;

    public Reader(Stream input)
    {
        //The UTF8 encoding parameter is not actually used; it's just there so that the leaveOpen parameter can be reached.
        this.reader = new BinaryReader(input, utf8, true);
    }

    public long Offset { get; private set; }

    public BinaryReader CheckedReader => this.reader ?? throw new ObjectDisposedException(nameof(Reader));

    public uint ReadUInt32()
    {
        var result = CheckedReader.ReadUInt32();
        this.Offset += 4;
        return result;
    }

    /// <summary>
    /// Reads a value that can only be 0 or 1, such as the mutability of a global.
    /// </summary>
    public byte ReadVarUInt1()
    {
        var initialOffset = this.Offset;
        var value = this.ReadVarUInt32();
        if (value > 1)
            throw new ModuleLoadException($"Expected 0 or 1, found {value}.", initialOffset);

        return (byte)value;
    }

    public bool TryReadVarUInt7(out byte result)
    {
        try
        {
            result = this.ReadVarUInt7();
            return true;
        }
        catch (EndOfStreamException)
        {
            result = 0;
            return false;
        }
    }

    public byte ReadVarUInt7() => (byte)(this.ReadVarUInt32() & 0b1111111);

    public sbyte ReadVarInt7() => (sbyte)(this.ReadVarInt32() & 0b11111111);

    public uint ReadVarUInt32()
    {
        var result = 0u;
        var shift = 0;
        var initialOffset = this.Offset;
        while (true)
        {
            uint value = this.ReadByte();
            if (shift == 28)
            {
                // The fifth byte carries the last 4 of the 32 bits: it cannot be followed by another, nor use its other bits.
                if ((value & 0x80) != 0)
                    throw new ModuleLoadException("Invalid LEB128 sequence: integer representation too long.", initialOffset);
                if ((value & 0x70) != 0)
                    throw new ModuleLoadException("Invalid LEB128 sequence: integer too large.", initialOffset);
            }

            result |= (value & 0x7F) << shift;
            if ((value & 0x80) == 0)
                break;
            shift += 7;
        }

        return result;
    }

    public int ReadVarInt32()
    {
        var result = 0;
        int current;
        var count = 0;
        var signBits = -1;
        var initialOffset = this.Offset;
        do
        {
            current = this.ReadByte();
            result |= (current & 0x7F) << (count * 7);
            signBits <<= 7;
            count++;
        } while (((current & 0x80) == 0x80) && count < 5);

        if ((current & 0x80) == 0x80)
            throw new ModuleLoadException("Invalid LEB128 sequence.", initialOffset);

        // The fifth byte carries the last 4 of the 32 bits; the 3 bits above them have to repeat the sign.
        if (count == 5 && (current & 0x78) is not 0 and not 0x78)
            throw new ModuleLoadException("Invalid LEB128 sequence: integer too large.", initialOffset);

        if (((signBits >> 1) & result) != 0)
            result |= signBits;

        return result;
    }

    public long ReadVarInt64()
    {
        var result = 0L;
        long current;
        var count = 0;
        var signBits = -1L;
        var initialOffset = this.Offset;
        do
        {
            current = this.ReadByte();
            result |= (current & 0x7F) << (count * 7);
            signBits <<= 7;
            count++;
        } while (((current & 0x80) == 0x80) && count < 10);

        if ((current & 0x80) == 0x80)
            throw new ModuleLoadException("Invalid LEB128 sequence.", initialOffset);

        // The tenth byte carries only the last of the 64 bits; the 6 bits above it have to repeat the sign.
        if (count == 10 && (current & 0x7F) is not 0 and not 0x7F)
            throw new ModuleLoadException("Invalid LEB128 sequence: integer too large.", initialOffset);

        if (((signBits >> 1) & result) != 0)
            result |= signBits;

        return result;
    }

    public float ReadFloat32()
    {
        var result = CheckedReader.ReadSingle();
        this.Offset += 4;
        return result;
    }

    public double ReadFloat64()
    {
        var result = CheckedReader.ReadDouble();
        this.Offset += 8;
        return result;
    }

    public string ReadString(uint length)
    {
        var initialOffset = this.Offset;
        var bytes = this.ReadBytes(length);
        try
        {
            return utf8.GetString(bytes, 0, bytes.Length);
        }
        catch (DecoderFallbackException x)
        {
            throw new ModuleLoadException("Invalid UTF-8 encoding.", initialOffset, x);
        }
    }

    public byte[] ReadBytes(uint length)
    {
        var result = CheckedReader.ReadBytes(checked((int)length));
        this.Offset += result.Length;

        // BinaryReader hands back whatever is left when the stream is shorter than requested instead of failing.
        if (result.Length != length)
            throw new EndOfStreamException();

        return result;
    }

    public byte ReadByte()
    {
        var result = CheckedReader.ReadByte();
        this.Offset++;
        return result;
    }

    #region IDisposable Support
    void Dispose(bool disposing)
    {
        if (this.reader == null || !disposing)
            return;

        try //Tolerate bad dispose implementations.
        {
            this.reader.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        this.reader = null;
    }

    ~Reader() => Dispose(false);

    /// <summary>
    /// Releases unmanaged resources associated with this instance.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
    #endregion
}
