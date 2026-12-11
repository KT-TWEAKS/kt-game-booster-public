using System;
using System.IO;
using System.Runtime.InteropServices;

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

        internal static IntPtr PinVerifiedModule(string filename)
        {
            // The engine is statically linked with /MT and its only dependencies
            // are Windows DLLs. The explicit path selects the engine itself; its
            // dependencies may not fall back to the install folder or PATH.
            const uint SearchSystem32 = 0x00000800;
            IntPtr module = LoadLibraryExW(Path.GetFullPath(filename), IntPtr.Zero, SearchSystem32);
            if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return module;
        }

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string filename, IntPtr file, uint flags);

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
