using System;
using System.IO;
using System.Text;

namespace Aerial
{
    static class TarHelper
    {
        public static string ExtractFileText(byte[] tarBytes, string fileName)
        {
            using (var stream = new MemoryStream(tarBytes))
            {
                var buffer = new byte[512];
                while (true)
                {
                    int read = stream.Read(buffer, 0, 512);
                    if (read < 512)
                        break;

                    bool empty = true;
                    for (int i = 0; i < 512; i++)
                    {
                        if (buffer[i] != 0)
                        {
                            empty = false;
                            break;
                        }
                    }
                    if (empty)
                        break;

                    string name = ReadCString(buffer, 0, 100);
                    long size = ParseOctal(buffer, 124, 12);
                    int typeFlag = buffer[156];

                    long dataOffset = stream.Position;
                    long padded = ((size + 511) / 512) * 512;

                    string shortName = Path.GetFileName(name.Replace('/', Path.DirectorySeparatorChar));
                    if ((typeFlag == 0 || typeFlag == '0') &&
                        (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(shortName, fileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        var content = new byte[size];
                        int got = stream.Read(content, 0, (int)size);
                        if (got != size)
                            throw new InvalidOperationException("Truncated tar entry: " + fileName);
                        return Encoding.UTF8.GetString(content);
                    }

                    stream.Position = dataOffset + padded;
                }
            }

            throw new FileNotFoundException("File not found in tar archive", fileName);
        }

        private static string ReadCString(byte[] buffer, int offset, int length)
        {
            int end = offset;
            int max = offset + length;
            while (end < max && buffer[end] != 0)
                end++;
            return Encoding.ASCII.GetString(buffer, offset, end - offset);
        }

        private static long ParseOctal(byte[] buffer, int offset, int length)
        {
            long value = 0;
            int end = offset + length;
            for (int i = offset; i < end; i++)
            {
                byte b = buffer[i];
                if (b == 0 || b == (byte)' ')
                    break;
                if (b < (byte)'0' || b > (byte)'7')
                    continue;
                value = (value << 3) + (b - (byte)'0');
            }
            return value;
        }
    }
}
