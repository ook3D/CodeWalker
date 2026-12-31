using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>
    /// The pipelines on disk: what the driver compiled, and for which adapter and driver. A file that is damaged or
    /// made for another driver reads as nothing, and is replaced by the next save.
    /// </summary>
    internal static class PipelineLibraryFile
    {
        private const uint Magic = 0x32504743;
        private const int FormatVersion = 1;
        private const int HashSize = 32;

        // Pipelines of shaders that have since changed stay in the library. Past this many it starts over.
        private const int MaximumNames = 4000;

        public static string GetPath(string folder, AdapterInformation adapter)
        {
            return Path.Combine(folder, $"pipelines-{adapter.VendorId:X4}-{adapter.DeviceId:X4}.bin");
        }

        public static byte[]? Read(string path, AdapterInformation adapter, HashSet<string> names)
        {
            names.Clear();
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                var file = File.ReadAllBytes(path);
                if (file.Length <= HashSize || !SHA256.HashData(file.AsSpan(HashSize)).AsSpan().SequenceEqual(file.AsSpan(0, HashSize)))
                {
                    return null;
                }
                using var reader = new BinaryReader(new MemoryStream(file, HashSize, file.Length - HashSize));
                if (reader.ReadUInt32() != Magic || reader.ReadInt32() != FormatVersion || reader.ReadInt32() != RootLayout.Version
                    || reader.ReadInt32() != adapter.VendorId || reader.ReadInt32() != adapter.DeviceId || reader.ReadInt64() != adapter.DriverVersion)
                {
                    return null;
                }
                var count = reader.ReadInt32();
                if (count > MaximumNames)
                {
                    return null;
                }
                for (var i = 0; i < count; i++)
                {
                    names.Add(reader.ReadString());
                }
                return reader.ReadBytes(reader.ReadInt32());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                names.Clear();
                return null;
            }
        }

        public static void Write(string path, AdapterInformation adapter, IReadOnlyCollection<string> names, byte[] library)
        {
            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write(new byte[HashSize]);
            writer.Write(Magic);
            writer.Write(FormatVersion);
            writer.Write(RootLayout.Version);
            writer.Write(adapter.VendorId);
            writer.Write(adapter.DeviceId);
            writer.Write(adapter.DriverVersion);
            writer.Write(names.Count);
            foreach (var name in names)
            {
                writer.Write(name);
            }
            writer.Write(library.Length);
            writer.Write(library);
            var file = stream.ToArray();
            SHA256.HashData(file.AsSpan(HashSize), file);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Another CodeWalker process may be reading the file, so it only ever sees a complete one.
            var temporary = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllBytes(temporary, file);
            File.Move(temporary, path, overwrite: true);
        }
    }
}
