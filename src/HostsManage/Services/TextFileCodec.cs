using System.Runtime.InteropServices;
using System.Text;

namespace HostsManage.Services;

public enum TextFileEncodingKind
{
    Utf8,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
    Utf32Le,
    Utf32Be,
    Ansi
}

public sealed class TextFileFormat
{
    public static TextFileFormat Default { get; } = new(TextFileEncodingKind.Utf8, Environment.NewLine, true);

    public TextFileFormat(TextFileEncodingKind encoding, string newLine, bool endsWithNewLine)
    {
        Encoding = encoding;
        NewLine = string.IsNullOrEmpty(newLine) ? Environment.NewLine : newLine;
        EndsWithNewLine = endsWithNewLine;
    }

    public TextFileEncodingKind Encoding { get; }
    public string NewLine { get; }
    public bool EndsWithNewLine { get; set; }

    public string Decode(byte[] bytes)
    {
        if (Encoding == TextFileEncodingKind.Ansi)
        {
            return AnsiText.Decode(bytes);
        }

        var (offset, codec) = GetEncoding();
        return codec.GetString(bytes, offset, Math.Max(0, bytes.Length - offset));
    }

    public byte[] Encode(string text)
    {
        if (Encoding == TextFileEncodingKind.Ansi)
        {
            return AnsiText.Encode(text);
        }

        var (_, codec) = GetEncoding();
        var body = codec.GetBytes(text);
        var preamble = codec.GetPreamble();
        if (preamble.Length == 0)
        {
            return body;
        }

        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private (int Offset, Encoding Codec) GetEncoding()
    {
        return Encoding switch
        {
            TextFileEncodingKind.Utf8Bom => (3, new UTF8Encoding(true, true)),
            TextFileEncodingKind.Utf8 => (0, new UTF8Encoding(false, true)),
            TextFileEncodingKind.Utf16Le => (2, new UnicodeEncoding(false, true, true)),
            TextFileEncodingKind.Utf16Be => (2, new UnicodeEncoding(true, true, true)),
            TextFileEncodingKind.Utf32Le => (4, new UTF32Encoding(false, true, true)),
            TextFileEncodingKind.Utf32Be => (4, new UTF32Encoding(true, true, true)),
            _ => (0, System.Text.Encoding.Latin1)
        };
    }

    public static TextFileFormat Detect(byte[] bytes)
    {
        TextFileEncodingKind encodingKind;
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            encodingKind = TextFileEncodingKind.Utf32Le;
        }
        else if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            encodingKind = TextFileEncodingKind.Utf32Be;
        }
        else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encodingKind = TextFileEncodingKind.Utf8Bom;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encodingKind = TextFileEncodingKind.Utf16Le;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encodingKind = TextFileEncodingKind.Utf16Be;
        }
        else
        {
            encodingKind = IsValidUtf8(bytes) ? TextFileEncodingKind.Utf8 : TextFileEncodingKind.Ansi;
        }

        string text;
        if (encodingKind == TextFileEncodingKind.Ansi)
        {
            text = AnsiText.Decode(bytes);
        }
        else
        {
            var format = new TextFileFormat(encodingKind, Environment.NewLine, true);
            text = format.Decode(bytes);
        }

        var newLine = DetectNewLine(text);
        return new TextFileFormat(encodingKind, newLine, text.EndsWith('\n') || text.EndsWith('\r'));
    }

    public static bool IsValidUtf8(byte[] bytes)
    {
        try
        {
            _ = new UTF8Encoding(false, true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    public static string DetectNewLine(string text)
    {
        if (text.Contains("\r\n", StringComparison.Ordinal))
        {
            return "\r\n";
        }

        if (text.Contains('\n'))
        {
            return "\n";
        }

        if (text.Contains('\r'))
        {
            return "\r";
        }

        return Environment.NewLine;
    }
}

public static class TextFileCodec
{
    public static (string Text, TextFileFormat Format) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var format = TextFileFormat.Detect(bytes);
        return (format.Decode(bytes), format);
    }

    public static (string Text, TextFileFormat Format) ReadBytes(byte[] bytes)
    {
        var format = TextFileFormat.Detect(bytes);
        return (format.Decode(bytes), format);
    }

    /// <summary>按 CR/LF/CRLF 拆分，同时正确处理末尾空行。</summary>
    public static List<string> SplitLines(string text, out bool endsWithNewLine)
    {
        if (text.Length == 0)
        {
            endsWithNewLine = false;
            return new List<string>();
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        endsWithNewLine = normalized.EndsWith('\n');
        var lines = normalized.Split('\n').ToList();
        if (endsWithNewLine)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    public static void WriteBytesAtomic(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(directory ?? Path.GetTempPath(), $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tempPath, path, null, ignoreMetadataErrors: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
                {
                    // 某些文件系统（例如部分网络盘/FAT）不支持 File.Replace，退回 Move。
                }
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // ignored
                }
            }
        }
    }
}

internal static class AnsiText
{
    private const uint CpAcp = 0;

    public static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        var count = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, null, 0);
        if (count <= 0)
        {
            return Encoding.Latin1.GetString(bytes);
        }

        var buffer = new char[count];
        count = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, buffer, buffer.Length);
        return count <= 0 ? Encoding.Latin1.GetString(bytes) : new string(buffer, 0, count);
    }

    public static byte[] Encode(string text)
    {
        if (text.Length == 0)
        {
            return Array.Empty<byte>();
        }

        var count = WideCharToMultiByte(CpAcp, 0, text.ToCharArray(), text.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
        if (count <= 0)
        {
            return Encoding.Latin1.GetBytes(text);
        }

        var buffer = new byte[count];
        count = WideCharToMultiByte(CpAcp, 0, text.ToCharArray(), text.Length, buffer, buffer.Length, IntPtr.Zero, IntPtr.Zero);
        if (count <= 0)
        {
            return Encoding.Latin1.GetBytes(text);
        }

        if (count == buffer.Length)
        {
            return buffer;
        }

        var result = new byte[count];
        Buffer.BlockCopy(buffer, 0, result, 0, count);
        return result;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint flags,
        byte[] multiByteStr,
        int cbMultiByte,
        [Out] char[]? wideCharStr,
        int cchWideChar);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int WideCharToMultiByte(
        uint codePage,
        uint flags,
        char[] wideCharStr,
        int cchWideChar,
        [Out] byte[]? multiByteStr,
        int cbMultiByte,
        IntPtr defaultChar,
        IntPtr usedDefaultChar);
}
