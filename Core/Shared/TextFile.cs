using System;
using System.IO;
using System.Text;

namespace ToWRearmedEditor
{
    /// <summary>
    /// A text file together with the encoding information needed to write it back unchanged.
    /// Game data is mostly UTF-8, but a few legacy INI files are CP1251 (Russian comments).
    /// </summary>
    public sealed class TextFileData
    {
        public string Path;
        public Encoding Encoding;
        public byte[] Bom;
        public string Text;
    }

    public static class TextFile
    {
        private static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Encoding Cp1251 = Encoding.GetEncoding(1251);

        public static TextFileData Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            TextFileData result = new TextFileData();
            result.Path = path;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                result.Bom = new byte[] { 0xEF, 0xBB, 0xBF };
                result.Encoding = Utf8NoBom;
                result.Text = result.Encoding.GetString(bytes, 3, bytes.Length - 3);
                return result;
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                result.Bom = new byte[] { 0xFF, 0xFE };
                result.Encoding = new UnicodeEncoding(false, false);
                result.Text = result.Encoding.GetString(bytes, 2, bytes.Length - 2);
                return result;
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                result.Bom = new byte[] { 0xFE, 0xFF };
                result.Encoding = new UnicodeEncoding(true, false);
                result.Text = result.Encoding.GetString(bytes, 2, bytes.Length - 2);
                return result;
            }

            try
            {
                result.Text = Utf8Strict.GetString(bytes);
                result.Encoding = Utf8NoBom;
            }
            catch (DecoderFallbackException)
            {
                // Old campaign data uses Cyrillic CP1251.
                result.Text = Cp1251.GetString(bytes);
                result.Encoding = Cp1251;
            }
            result.Bom = new byte[0];
            return result;
        }

        public static void Write(string path, string text, Encoding encoding, byte[] bom)
        {
            byte[] body = encoding.GetBytes(text);
            byte[] data;
            if (bom != null && bom.Length > 0)
            {
                data = new byte[bom.Length + body.Length];
                Buffer.BlockCopy(bom, 0, data, 0, bom.Length);
                Buffer.BlockCopy(body, 0, data, bom.Length, body.Length);
            }
            else
            {
                data = body;
            }
            WriteBytesAtomic(path, data);
        }

        public static void WriteBytesAtomic(string path, byte[] data)
        {
            string tempPath = path + ".towtmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tempPath, data);
                ReplaceFile(tempPath, path);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }

        public static void ReplaceFile(string tempPath, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                try
                {
                    File.Replace(tempPath, targetPath, null, true);
                    return;
                }
                catch (IOException)
                {
                    // Fallback when File.Replace is blocked by antivirus/attributes on a target.
                }
                catch (UnauthorizedAccessException)
                {
                    throw;
                }
            }
            File.Copy(tempPath, targetPath, true);
        }

        public static void Write(TextFileData data)
        {
            Write(data.Path, data.Text, data.Encoding, data.Bom);
        }

        public static bool LooksBinary(byte[] bytes)
        {
            int check = Math.Min(bytes.Length, 2048);
            for (int i = 0; i < check; i++)
            {
                byte b = bytes[i];
                if (b == 0) return true;
            }
            return false;
        }
    }
}
