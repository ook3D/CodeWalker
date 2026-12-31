using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using SharpGen.Runtime;
using D12 = Vortice.Direct3D12;

namespace CodeWalker.Rendering.Direct3D12
{
    /// <summary>Everything a draw depends on that Direct3D 12 compiles into one object, packed for a fast lookup.</summary>
    internal readonly record struct PipelineKey(ulong Objects, ulong Targets, ulong Formats, uint SampleMask);

    /// <summary>
    /// Compiled pipelines by content. All devices on one adapter share it: Direct3D 12 gives them the same native
    /// device anyway, so a second window finds everything the first one compiled.
    /// </summary>
    internal sealed class PipelineCache
    {
        private static readonly Lock sharedLock = new();
        private static readonly Dictionary<(IntPtr Device, string? Folder), PipelineCache> shared = [];

        private readonly Lock cacheLock = new();
        private readonly Dictionary<string, D12.ID3D12PipelineState> pipelines = [];
        private readonly HashSet<string> names = [];
        private readonly (IntPtr Device, string? Folder) identity;
        private readonly D12.ID3D12Device1? device;
        private readonly AdapterInformation adapter;
        private readonly string? path;
        private D12.ID3D12PipelineLibrary? library;
        private byte[]? libraryData;
        private int users = 1;
        private bool changed;

        public int CompiledCount { get; private set; }
        public int LoadedCount { get; private set; }

        private PipelineCache((IntPtr, string?) identity, D12.ID3D12Device native, AdapterInformation adapter, string? folder)
        {
            this.identity = identity;
            this.adapter = adapter;
            if (folder == null)
            {
                return;
            }
            device = native.QueryInterfaceOrNull<D12.ID3D12Device1>();
            if (device == null)
            {
                return;
            }
            path = PipelineLibraryFile.GetPath(folder, adapter);
            libraryData = PipelineLibraryFile.Read(path, adapter, names);
            if (libraryData is { Length: > 0 } && !TryOpen(libraryData))
            {
                names.Clear();
                libraryData = null;
            }
            if (library == null && !TryOpen([]))
            {
                path = null;
            }
        }

        // The library keeps reading from this memory, so the array is pinned for as long as it exists.
        private System.Runtime.InteropServices.GCHandle libraryPin;

        private bool TryOpen(byte[] data)
        {
            if (data.Length > 0)
            {
                libraryPin = System.Runtime.InteropServices.GCHandle.Alloc(data, System.Runtime.InteropServices.GCHandleType.Pinned);
            }
            if (device!.CreatePipelineLibrary(data, out library).Success)
            {
                return true;
            }
            library = null;
            if (libraryPin.IsAllocated)
            {
                libraryPin.Free();
            }
            return false;
        }

        public static PipelineCache Acquire(D12.ID3D12Device native, AdapterInformation adapter, string? folder)
        {
            lock (sharedLock)
            {
                var identity = (native.NativePointer, folder);
                if (shared.TryGetValue(identity, out var cache))
                {
                    cache.users++;
                }
                else
                {
                    cache = new PipelineCache(identity, native, adapter, folder);
                    shared.Add(identity, cache);
                }
                return cache;
            }
        }

        public void Release()
        {
            lock (sharedLock)
            {
                if (--users > 0)
                {
                    return;
                }
                shared.Remove(identity);
            }
            Save();
            lock (cacheLock)
            {
                foreach (var pipeline in pipelines.Values)
                {
                    pipeline.Dispose();
                }
                pipelines.Clear();
                library?.Dispose();
                library = null;
                if (libraryPin.IsAllocated)
                {
                    libraryPin.Free();
                }
                device?.Dispose();
            }
        }

        /// <summary>A name that stays the same between runs for as long as the pipeline does.</summary>
        public static string GetName(params ReadOnlySpan<string> parts)
        {
            var text = new StringBuilder();
            foreach (var part in parts)
            {
                text.Append(part).Append('|');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        public D12.ID3D12PipelineState Get(string name, Func<D12.ID3D12PipelineLibrary, D12.ID3D12PipelineState> load, Func<D12.ID3D12PipelineState> compile)
        {
            lock (cacheLock)
            {
                if (pipelines.TryGetValue(name, out var pipeline))
                {
                    return pipeline;
                }
                if (library != null && names.Contains(name))
                {
                    try
                    {
                        pipeline = load(library);
                        pipelines.Add(name, pipeline);
                        LoadedCount++;
                        return pipeline;
                    }
                    catch (SharpGenException ex)
                    {
                        Trace.WriteLine($"Stored pipeline {name} was refused: {ex.Message}");
                    }
                }
                pipeline = compile();
                pipelines.Add(name, pipeline);
                CompiledCount++;
                if (library != null && names.Add(name))
                {
                    try
                    {
                        library.StorePipeline(name, pipeline);
                        changed = true;
                    }
                    catch (SharpGenException ex)
                    {
                        names.Remove(name);
                        Trace.WriteLine($"Pipeline {name} cannot be stored: {ex.Message}");
                    }
                }
                return pipeline;
            }
        }

        /// <summary>Failing to write only costs the compile time again on the next start.</summary>
        public unsafe void Save()
        {
            lock (cacheLock)
            {
                if (!changed || library == null || path == null)
                {
                    return;
                }
                try
                {
                    var data = new byte[checked((int)(nuint)library.SerializedSize)];
                    fixed (byte* target = data)
                    {
                        library.Serialize((IntPtr)target, (nuint)data.Length);
                    }
                    PipelineLibraryFile.Write(path, adapter, names, data);
                    changed = false;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SharpGenException)
                {
                    Trace.WriteLine("The pipeline cache was not saved: " + ex.Message);
                }
            }
        }
    }
}
