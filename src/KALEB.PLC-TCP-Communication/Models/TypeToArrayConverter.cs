namespace KALEB.PLC_TCP_Communication;

public static class TypeToArrayConverter
{
    public static void SetBitInByte(ref byte data, int bitIndex, bool value)
    {
        if (bitIndex < 0 || bitIndex > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(bitIndex));
        }

        if (value)
        {
            data |= (byte)(1 << bitIndex);
        }
        else
        {
            data &= (byte)~(1 << bitIndex);
        }
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, ushort value)
    {
        WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, short value)
    {
        WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, uint value)
    {
        WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, int value)
    {
        WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, float value) // REAL
    {
    WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    public static void WriteIntoByteArray(ref byte[] data, int startIndex, bool bigEndian, double value)
    {
        WriteIntoByteArrayCore(ref data, startIndex, bigEndian, BitConverter.GetBytes(value));
    }

    private static void WriteIntoByteArrayCore(ref byte[] data, int startIndex, bool bigEndian, byte[] valueBytes)
    {
        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        if (startIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        }

        if (BitConverter.IsLittleEndian && bigEndian)
        {
            Array.Reverse(valueBytes);
        }

        var requiredLength = startIndex + valueBytes.Length;
        if (data.Length < requiredLength)
        {
            throw new ArgumentOutOfRangeException($"{nameof(data)} array with length {data.Length} " +
                                                  $"is to short for startindex {startIndex} " +
                                                  $"and value length {valueBytes.Length}.");
        }

        Buffer.BlockCopy(valueBytes, 0, data, startIndex, valueBytes.Length);
    }

    public static bool GetBitFromByte(byte data, int bitIndex)
    {
        if (bitIndex < 0 || bitIndex > 7)
        {
            throw new ArgumentOutOfRangeException(nameof(bitIndex));
        }

        return (data & (1 << bitIndex)) != 0;
    }
}
