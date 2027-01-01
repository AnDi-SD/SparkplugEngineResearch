using System.Text;

namespace WinxSaveEditor;

internal static class HexBytes
{
    public static string Format(ReadOnlySpan<byte> bytes, ByteRadix radix = ByteRadix.Hexadecimal)
    {
        var result = new StringBuilder();
        int width = DigitWidth(radix);
        int bytesPerLine = radix == ByteRadix.Binary ? 8 : 16;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i != 0)
            {
                if (i % bytesPerLine == 0)
                    result.AppendLine();
                else
                    result.Append(' ');
            }
            result.Append(radix == ByteRadix.Hexadecimal ? bytes[i].ToString("X2")
                : Convert.ToString(bytes[i], (int)radix).PadLeft(width, '0'));
        }
        return result.ToString();
    }

    public static string Preview(ReadOnlySpan<byte> bytes, ByteRadix radix = ByteRadix.Hexadecimal)
    {
        const int limit = 16;
        string value = Format(bytes[..Math.Min(bytes.Length, limit)], radix).ReplaceLineEndings(" ");
        return bytes.Length > limit ? value + " …" : value;
    }

    public static byte[] Parse(string text, int trackOffset, out int selectionStart, out int selectionLength,
        int trackSize = 0, ByteRadix radix = ByteRadix.Hexadecimal)
    {
        var bytes = new List<byte>();
        int width = DigitWidth(radix);
        bool fixedWidth = radix is ByteRadix.Binary or ByteRadix.Hexadecimal;
        selectionStart = 0;
        selectionLength = 0;
        int tokenStart = 0;
        int digits = 0;
        int value = 0;
        int end = 0;
        int start = 0;

        void FinishByte(int tokenEnd)
        {
            if (bytes.Count == trackOffset)
                start = tokenStart;
            bytes.Add((byte)value);
            if (bytes.Count == trackOffset + trackSize)
                end = tokenEnd;
            digits = value = 0;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (char.IsWhiteSpace(character))
            {
                if (!fixedWidth && digits != 0)
                    FinishByte(i);
                continue;
            }

            int digit = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'A' and <= 'F' => character - 'A' + 10,
                >= 'a' and <= 'f' => character - 'a' + 10,
                _ => -1
            };
            if (digit < 0 || digit >= (int)radix)
                throw new FormatException($"Недопустимая цифра в позиции {i + 1} для основания {(int)radix}.");
            if (digits == 0)
                tokenStart = i;
            value = value * (int)radix + digit;
            digits++;
            if (digits > width || value > byte.MaxValue)
                throw new FormatException($"Байт в позиции {tokenStart + 1} должен иметь значение от 0 до 255.");
            if (fixedWidth && digits == width)
                FinishByte(i + 1);
        }

        if (digits != 0)
        {
            if (fixedWidth)
                throw new FormatException($"Для основания {(int)radix} один байт состоит из {width} цифр.");
            FinishByte(text.Length);
        }
        if (trackOffset >= 0 && trackSize > 0 && end > start)
        {
            selectionStart = start;
            selectionLength = end - start;
        }
        return bytes.ToArray();
    }

    public static byte[] Parse(string text, ByteRadix radix = ByteRadix.Hexadecimal) =>
        Parse(text, -1, out _, out _, radix: radix);

    private static int DigitWidth(ByteRadix radix) => radix switch
    {
        ByteRadix.Binary => 8,
        ByteRadix.Octal or ByteRadix.Decimal => 3,
        ByteRadix.Hexadecimal => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(radix))
    };
}

internal enum ByteRadix { Binary = 2, Octal = 8, Decimal = 10, Hexadecimal = 16 }
