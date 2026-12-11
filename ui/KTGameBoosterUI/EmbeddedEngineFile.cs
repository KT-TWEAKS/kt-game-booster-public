using System;
using System.IO;

namespace KTGameBooster
{
    internal static class EmbeddedEngineFile
    {
        internal static FileStream OpenVerified(string path, Stream resource)
        {
            if (resource == null) throw new InvalidDataException("Motor incorporado não encontrado.");
            byte[] expected;
            using (var data = new MemoryStream())
            {
                resource.CopyTo(data);
                expected = data.ToArray();
            }
            if (expected.Length == 0) throw new InvalidDataException("Recurso do motor está vazio.");

            FileStream existing = Check(path, expected);
            if (existing != null) return existing;

            string staged = path + ".engine-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(expected, 0, expected.Length);
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(staged, path, null, true);
                else File.Move(staged, path);

                return Check(path, expected) ??
                    throw new InvalidDataException("O motor no disco não confere com o recurso incorporado.");
            }
            finally
            {
                try { File.Delete(staged); } catch { }
            }
        }

        private static FileStream Check(string path, byte[] expected)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("O destino do motor não é um arquivo local regular.");

            var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bool accepted = false;
            try
            {
                if (file.Length != expected.Length) return null;
                var buffer = new byte[81920];
                int offset = 0;
                while (offset < expected.Length)
                {
                    int size = file.Read(buffer, 0, Math.Min(buffer.Length, expected.Length - offset));
                    if (size == 0) return null;
                    for (int i = 0; i < size; i++)
                        if (buffer[i] != expected[offset + i]) return null;
                    offset += size;
                }
                file.Position = 0;
                accepted = true;
                return file;
            }
            finally
            {
                if (!accepted) file.Dispose();
            }
        }
    }
}
