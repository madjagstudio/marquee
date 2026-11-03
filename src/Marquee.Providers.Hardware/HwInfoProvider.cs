using System.IO.MemoryMappedFiles;
using Marquee.Core.Sensors;

namespace Marquee.Providers.Hardware;

/// The alternative hardware source: reads HWiNFO's shared memory while HWiNFO is running with
/// Settings → Shared Memory Support turned on. Needs no driver of Marquee's own.
public sealed class HwInfoProvider : ISensorProvider, IRawReadings
{
    const string MutexName = @"Global\HWiNFO_SM2_MUTEX";
    readonly string _mutexName;
    readonly string _mapName;

    public HwInfoProvider() : this(MutexName, HwInfoSharedMemory.MapName) { }

    // Isolated named objects let tests exercise the real read without touching a running HWiNFO instance.
    internal HwInfoProvider(string mutexName, string mapName)
    {
        _mutexName = mutexName;
        _mapName = mapName;
    }

    public string Name => "Hardware sensors (HWiNFO)";
    public TimeSpan Interval => TimeSpan.FromSeconds(1);

    public IReadOnlyList<RawReading> LastReadings { get; private set; } = [];

    public void Poll(SensorStore store)
    {
        var memory = ReadSharedMemory();
        if (memory is null)
        {
            return; // No new sample: leave stored values to expire at their existing TTL.
        }
        Poll(store, memory);
    }

    /// The poll after the read, apart so tests can feed it shared memory of their own.
    internal void Poll(SensorStore store, ReadOnlySpan<byte> memory)
    {
        var parsed = HwInfoSharedMemory.Parse(memory);
        var readings = HwInfoSharedMemory.ToHardware(parsed);
        LastReadings = HwInfoSharedMemory.ToRaw(parsed);
        foreach (var (key, value) in HardwareKeyMap.Map(readings))
            store.Set(key, value, LibreHardwareMonitorProvider.Ttl);
    }

    public void Dispose() { }

    /// HWiNFO holds its mutex while it rewrites the block; take it briefly so a read never sees half an update.
    byte[]? ReadSharedMemory()
    {
        using var mutex = Mutex.TryOpenExisting(_mutexName, out var existing) ? existing : null;
        var locked = false;
        try
        {
            try
            {
                locked = mutex?.WaitOne(100) == true;
            }
            catch (AbandonedMutexException)
            {
                locked = true;
            }

            if (mutex is not null && !locked) return null;

            using var map = MemoryMappedFile.OpenExisting(_mapName, MemoryMappedFileRights.Read);
            using var view = map.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
            var memory = new byte[view.Length];
            view.ReadExactly(memory);
            return memory;
        }
        catch (FileNotFoundException)
        {
            throw new InvalidOperationException(
                "HWiNFO's shared memory isn't available. Start HWiNFO (sensors-only mode is enough) and turn on Settings → Shared Memory Support.");
        }
        finally
        {
            if (locked) mutex!.ReleaseMutex();
        }
    }
}
