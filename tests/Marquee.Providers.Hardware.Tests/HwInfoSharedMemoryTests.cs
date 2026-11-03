using System.IO.MemoryMappedFiles;
using Marquee.Core.Sensors;
using static Marquee.Providers.Hardware.Tests.HwInfoFixture;

namespace Marquee.Providers.Hardware.Tests;

public class HwInfoSharedMemoryTests
{
    [Fact]
    public void Mutex_timeout_skips_torn_memory_without_refreshing_values_and_recovers_after_release()
    {
        var name = $"Marquee-HwInfo-test-{Guid.NewGuid():N}";
        using var mutex = new Mutex(false, name + "-mutex");
        var memory = Build(Sensors, Readings);
        using var map = MemoryMappedFile.CreateNew(name + "-map", memory.Length);
        using var view = map.CreateViewAccessor();
        view.WriteArray(0, memory, 0, memory.Length);
        using var provider = new HwInfoProvider(name + "-mutex", name + "-map");
        var now = DateTimeOffset.UtcNow;
        var store = new SensorStore(() => now);
        provider.Poll(store);
        Assert.True(store.Snapshot().TryGet("gpu.temp", out _));
        Assert.NotEmpty(provider.LastReadings);
        var lastReadings = provider.LastReadings;

        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // Mutex ownership is thread-affine; the poll must run on a different thread from the writer.
        var writer = new Thread(() =>
        {
            mutex.WaitOne();
            try
            {
                view.Write(0, 0u); // An unfinished update with an invalid signature.
                held.Set();
                release.Wait();
                view.WriteArray(0, memory, 0, memory.Length);
            }
            finally { mutex.ReleaseMutex(); }
        });
        writer.Start();
        try
        {
            Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
            now += TimeSpan.FromSeconds(1);
            provider.Poll(store);
            Assert.True(store.Snapshot().TryGet("gpu.temp", out _));
            Assert.Single(store.Snapshot().History("gpu.temp"));
            Assert.Same(lastReadings, provider.LastReadings);

            now += LibreHardwareMonitorProvider.Ttl;
            provider.Poll(store);
            Assert.False(store.Snapshot().TryGet("gpu.temp", out _));
            Assert.Single(store.Snapshot().History("gpu.temp"));
            Assert.Same(lastReadings, provider.LastReadings);
        }
        finally
        {
            release.Set();
            Assert.True(writer.Join(TimeSpan.FromSeconds(5)));
        }

        provider.Poll(store);
        Assert.True(store.Snapshot().TryGet("gpu.temp", out var recovered));
        Assert.Equal(58, recovered.Number);
        Assert.Equal(2, store.Snapshot().History("gpu.temp").Count);
        Assert.NotEmpty(provider.LastReadings);
    }

    static readonly string[] Sensors =
    [
        "System: ASUS ROG STRIX X670E-E",
        "CPU [#0]: AMD Ryzen 9 7950X: Enhanced",
        "GPU [#0]: NVIDIA GeForce RTX 4090",
        "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)",
    ];

    static readonly Reading[] Readings =
    [
        new(HwInfoReadingType.Usage, 0, "Physical Memory Load", "%", 41.5),
        new(HwInfoReadingType.Other, 0, "Physical Memory Used", "MB", 26_000),
        new(HwInfoReadingType.Temperature, 1, "CPU (Tctl/Tdie)", "°C", 71.25),
        new(HwInfoReadingType.Usage, 1, "Total CPU Usage", "%", 12),
        new(HwInfoReadingType.Clock, 1, "Core 0 Clock (perf #1)", "MHz", 5450),
        new(HwInfoReadingType.Clock, 1, "Core 1 Clock (perf #2)", "MHz", 5700),
        new(HwInfoReadingType.Clock, 1, "Bus Clock", "MHz", 100),
        new(HwInfoReadingType.Power, 1, "CPU Package Power", "W", 88),
        new(HwInfoReadingType.Voltage, 1, "CPU Core Voltage (SVI3 TFN)", "V", 1.2),
        new(HwInfoReadingType.Temperature, 2, "GPU Temperature", "°C", 58),
        new(HwInfoReadingType.Usage, 2, "GPU Core Load", "%", 97),
        new(HwInfoReadingType.Other, 2, "GPU Memory Allocated", "MB", 8192),
        new(HwInfoReadingType.Fan, 3, "Chassis1", "RPM", 900, UserLabel: "Front Intake"),
        new(HwInfoReadingType.Fan, 3, "CPU", "RPM", 1250),
    ];

    [Fact]
    public void Parse_reads_sensors_and_readings_using_the_header_sizes()
    {
        var readings = HwInfoSharedMemory.Parse(Build(Sensors, Readings));

        Assert.Equal(Readings.Length, readings.Count);
        Assert.Equal(new HwInfoReading("CPU [#0]: AMD Ryzen 9 7950X: Enhanced", HwInfoReadingType.Temperature, "CPU (Tctl/Tdie)", "", "°C", 71.25), readings[2]);
        Assert.Equal("Front Intake", readings[12].UserLabel);
    }

    [Fact]
    public void Readings_map_to_canonical_keys_end_to_end()
    {
        var keys = HardwareKeyMap.Map(HwInfoSharedMemory.ToHardware(HwInfoSharedMemory.Parse(Build(Sensors, Readings))));

        Assert.Equal(71.25, keys["cpu.temp"]);
        Assert.Equal(12, keys["cpu.load"]);
        Assert.Equal(5700, keys["cpu.clock"]);
        Assert.Equal(88, keys["cpu.power"]);
        Assert.Equal(58, keys["gpu.temp"]);
        Assert.Equal(97, keys["gpu.load"]);
        Assert.Equal(8192.0 * 1024 * 1024, keys["gpu.vram_used"]);
        Assert.Equal(41.5, keys["ram.used_pct"]);
        Assert.Equal(26_000.0 * 1024 * 1024, keys["ram.used"]);
        Assert.Equal(900, keys["fan.front_intake"]);
        Assert.Equal(1250, keys["fan.cpu"]);
        Assert.Equal(1.2, keys["cpu.voltage"]);
    }

    [Fact]
    public void Intel_and_nvidia_voltages_and_gpu_fans_as_hwinfo_names_them()
    {
        // A Core i7-12700K and an RTX 3080 in HWiNFO. Its CPU sensor here has only the cores' requested voltages, so the
        // motherboard's measured Vcore is preferred; the card's fans also keep their fan.* keys.
        string[] sensors =
        [
            "CPU [#0]: Intel Core i7-12700K",
            "GPU [#0]: NVIDIA GeForce RTX 3080",
            "MSI MPG Z690 EDGE WIFI DDR4 (MS-7D31) (Nuvoton NCT6687D)",
        ];
        Reading[] readings =
        [
            new(HwInfoReadingType.Voltage, 0, "Core VIDs (avg)", "V", 1.302),
            new(HwInfoReadingType.Voltage, 1, "GPU Core Voltage", "V", 0.881),
            new(HwInfoReadingType.Fan, 1, "GPU Fan1", "RPM", 1310),
            new(HwInfoReadingType.Fan, 1, "GPU Fan2", "RPM", 1295),
            new(HwInfoReadingType.Voltage, 2, "Vcore", "V", 1.264),
            new(HwInfoReadingType.Voltage, 2, "+12V", "V", 12.096),
            new(HwInfoReadingType.Fan, 2, "CPU", "RPM", 1180),
        ];

        var keys = HardwareKeyMap.Map(HwInfoSharedMemory.ToHardware(HwInfoSharedMemory.Parse(Build(sensors, readings))));

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["cpu.voltage"] = 1.264, ["gpu.voltage"] = 0.881, ["gpu.fan"] = 1310,
                ["fan.gpu_fan1"] = 1310, ["fan.gpu_fan2"] = 1295, ["fan.cpu"] = 1180,
            },
            keys);
    }

    [Fact]
    public void Ryzen_and_radeon_voltages_as_hwinfo_names_them()
    {
        // A Ryzen 9 7950X and a Radeon RX 7900 XTX: the averaged VIDs come first in HWiNFO's list, but the measured SVI3
        // core voltage wins.
        string[] sensors =
        [
            "CPU [#0]: AMD Ryzen 9 7950X",
            "CPU [#0]: AMD Ryzen 9 7950X: Enhanced",
            "GPU [#0]: AMD Radeon RX 7900 XTX",
        ];
        Reading[] readings =
        [
            new(HwInfoReadingType.Voltage, 0, "Core VIDs (avg)", "V", 1.35),
            new(HwInfoReadingType.Voltage, 1, "CPU Core Voltage (SVI3 TFN)", "V", 1.28),
            new(HwInfoReadingType.Voltage, 1, "SoC Voltage (SVI3 TFN)", "V", 1.25),
            new(HwInfoReadingType.Voltage, 2, "GPU Core Voltage (VDDCR_GFX)", "V", 1.07),
            new(HwInfoReadingType.Voltage, 2, "GPU Memory Voltage (VDDIO_MEM)", "V", 1.35),
            new(HwInfoReadingType.Fan, 2, "GPU Fan", "RPM", 1450),
        ];

        var keys = HardwareKeyMap.Map(HwInfoSharedMemory.ToHardware(HwInfoSharedMemory.Parse(Build(sensors, readings))));

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["cpu.voltage"] = 1.28, ["gpu.voltage"] = 1.07, ["gpu.fan"] = 1450, ["fan.gpu_fan"] = 1450,
            },
            keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_an_integrated_gpu_and_a_card_gpu_voltage_and_gpu_fan_come_from_the_card(bool integratedFirst)
    {
        // A Ryzen 7 7700X's integrated GPU and an RTX 4080. HWiNFO numbers GPUs in its own order, which can put the
        // integrated one first, and the integrated GPU's AMD label ranks above the card's NVIDIA one. The card holds
        // the most dedicated memory, so its readings win, in either order.
        string[] sensors = integratedFirst
            ? ["GPU [#0]: AMD Radeon(TM) Graphics", "GPU [#1]: NVIDIA GeForce RTX 4080"]
            : ["GPU [#0]: NVIDIA GeForce RTX 4080", "GPU [#1]: AMD Radeon(TM) Graphics"];
        var (integrated, card) = integratedFirst ? (0, 1) : (1, 0);
        Reading[] readings =
        [
            new(HwInfoReadingType.Temperature, 0, "GPU Temperature", "°C", 50),
            new(HwInfoReadingType.Temperature, 1, "GPU Temperature", "°C", 60),
            new(HwInfoReadingType.Voltage, integrated, "GPU Core Voltage (VDDCR_GFX)", "V", 1.1),
            new(HwInfoReadingType.Other, integrated, "GPU D3D Memory Dedicated", "MB", 310),
            new(HwInfoReadingType.Voltage, card, "GPU Core Voltage", "V", 0.925),
            new(HwInfoReadingType.Fan, card, "GPU Fan1", "RPM", 1310),
            new(HwInfoReadingType.Other, card, "GPU Memory Allocated", "MB", 2150),
        ];

        var keys = HardwareKeyMap.Map(HwInfoSharedMemory.ToHardware(HwInfoSharedMemory.Parse(Build(sensors, readings))));

        Assert.Equal(0.925, keys["gpu.voltage"]);
        Assert.Equal(1310, keys["gpu.fan"]);
        Assert.Equal(integratedFirst ? 60 : 50, keys["gpu.temp"]); // the card, whichever GPU HWiNFO lists first
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Radeon_rx_7800_xt_readings_use_the_card_with_either_gpu_naming_style_and_order(bool modernNames, bool integratedFirst)
    {
        // HWiNFO 8.54 on a Ryzen 7 9800X3D and RX 7800 XT. Values not captured in the report are illustrative;
        // distinct voltages make choosing the wrong GPU visible, and the extra labels must not win a key.
        var cardName = $"{(modernNames ? "dGPU" : "GPU")} [#0]: AMD Radeon RX 7800 XT";
        var integratedName = $"{(modernNames ? "iGPU" : "GPU")} [#1]: AMD Radeon";
        string[] sensors = integratedFirst ? [integratedName, cardName, "System"] : [cardName, integratedName, "System"];
        var (integrated, card) = integratedFirst ? (0, 1) : (1, 0);
        Reading[] readings =
        [
            new(HwInfoReadingType.Temperature, card, "GPU Temperature", "°C", 30),
            new(HwInfoReadingType.Temperature, card, "GPU Hot Spot Temperature", "°C", 37),
            new(HwInfoReadingType.Temperature, card, "GPU Memory Junction Temperature", "°C", 36),
            new(HwInfoReadingType.Clock, card, "GPU Shader Clock", "MHz", 1537),
            new(HwInfoReadingType.Clock, card, "GPU Memory Clock", "MHz", 2400),
            new(HwInfoReadingType.Clock, card, "GPU SoC Clock", "MHz", 1000),
            new(HwInfoReadingType.Clock, card, "GPU Front End Clock", "MHz", 1700),
            new(HwInfoReadingType.Usage, card, "GPU Utilization", "%", 23),
            new(HwInfoReadingType.Usage, card, "GPU D3D Usage", "%", 19),
            new(HwInfoReadingType.Power, card, "Total Graphics Power (TGP)", "W", 27.5),
            new(HwInfoReadingType.Power, card, "Total Board Power (TBP)", "W", 51.4),
            new(HwInfoReadingType.Power, card, "GPU PPT (Sustained)", "W", 28),
            new(HwInfoReadingType.Power, card, "GPU Core Power (VDDCR_GFX)", "W", 3),
            new(HwInfoReadingType.Voltage, card, "GPU Core Voltage (VDDCR_GFX)", "V", 0.9),
            new(HwInfoReadingType.Fan, card, "GPU Fan", "RPM", 1200),
            new(HwInfoReadingType.Other, card, "GPU D3D Memory Dedicated", "MB", 3672),
            new(HwInfoReadingType.Other, card, "GPU D3D Memory Dynamic", "MB", 128),
            new(HwInfoReadingType.Other, card, "GPU Memory Usage", "MB", 1865972),
            new(HwInfoReadingType.Temperature, integrated, "GPU Temperature", "°C", 44.25),
            new(HwInfoReadingType.Clock, integrated, "GPU Clock", "MHz", 600),
            new(HwInfoReadingType.Usage, integrated, "GPU Utilization", "%", 0),
            new(HwInfoReadingType.Power, integrated, "GPU Core Power (VDDCR_GFX)", "W", 60),
            new(HwInfoReadingType.Voltage, integrated, "GPU Core Voltage (VDDCR_GFX)", "V", 1.1),
            new(HwInfoReadingType.Other, integrated, "GPU D3D Memory Dedicated", "MB", 0.29),
            new(HwInfoReadingType.Other, 2, "Physical Memory Available", "MB", 6991),
            new(HwInfoReadingType.Other, 2, "Physical Memory Used", "MB", 24912),
            new(HwInfoReadingType.Other, 2, "Physical Memory Load", "%", 78),
        ];
        // Reorder the readings as well as the sensor table: the mapper sees reading order.
        var memory = Build(sensors, readings.OrderBy(r => r.Sensor).ToArray());
        using var provider = new HwInfoProvider();
        var store = new SensorStore();

        provider.Poll(store, memory);

        var snapshot = store.Snapshot();
        var expected = new Dictionary<string, double>
        {
            ["gpu.temp"] = 30, ["gpu.hotspot"] = 37, ["gpu.load"] = 23, ["gpu.clock"] = 1537,
            ["gpu.power"] = 51.4, ["gpu.voltage"] = 0.9, ["gpu.vram_used"] = 3672.0 * 1024 * 1024,
            ["gpu.fan"] = 1200, ["fan.gpu_fan"] = 1200,
            ["ram.used_pct"] = 78, ["ram.used"] = 24912.0 * 1024 * 1024,
            ["ram.available"] = 6991.0 * 1024 * 1024, ["ram.total"] = 31903.0 * 1024 * 1024,
        };
        foreach (var (key, value) in expected)
        {
            Assert.True(snapshot.TryGet(key, out var actual), $"Missing {key}");
            Assert.Equal(value, actual.Number);
        }
        Assert.False(snapshot.TryGet("gpu.vram_total", out _));
        Assert.False(snapshot.TryGet("gpu.vram_free", out _));
        Assert.False(snapshot.TryGet("gpu.vram_used_pct", out _));
    }

    [Theory]
    [InlineData("GPU")]
    [InlineData("dGPU")]
    [InlineData("iGPU")]
    public void Gpu_prefixes_classify_and_group_numbered_sensors(string prefix)
    {
        var device = $"{prefix} [#0]: AMD Radeon";
        HwInfoReading[] readings =
        [
            new(device, HwInfoReadingType.Temperature, "GPU Temperature", "", "°C", 30),
            new($"{device}: Enhanced", HwInfoReadingType.Clock, "GPU Clock", "", "MHz", 1537),
        ];

        Assert.All(HwInfoSharedMemory.ToHardware(readings), r =>
        {
            Assert.Equal(HardwareKind.Gpu, r.Hardware);
            Assert.Equal(device, r.Device);
        });
        Assert.All(HwInfoSharedMemory.ToRaw(readings), r =>
        {
            Assert.Equal(HardwareKind.Gpu, r.Hardware);
            Assert.Equal(device, r.Device);
        });
    }

    [Fact]
    public void Other_percent_readings_become_load_without_changing_the_raw_type()
    {
        HwInfoReading[] readings = [new("System", HwInfoReadingType.Other, "Physical Memory Load", "", "%", 78)];

        Assert.Equal(new HardwareReading(HardwareKind.Memory, ReadingKind.Load, "Physical Memory Load", 78)
            { Device = "System" }, Assert.Single(HwInfoSharedMemory.ToHardware(readings)));
        Assert.Equal("Other", Assert.Single(HwInfoSharedMemory.ToRaw(readings)).Type);
    }

    [Fact]
    public void Readings_carry_their_device_one_for_each_of_hwinfos_numbered_devices()
    {
        var readings = HwInfoSharedMemory.ToHardware(
        [
            new HwInfoReading("CPU [#0]: AMD Ryzen 9 7950X", HwInfoReadingType.Voltage, "Core VIDs (avg)", "", "V", 1.35),
            new HwInfoReading("CPU [#0]: AMD Ryzen 9 7950X: Enhanced", HwInfoReadingType.Voltage, "CPU Core Voltage (SVI3 TFN)", "", "V", 1.28),
            new HwInfoReading("GPU [#1]: NVIDIA GeForce RTX 4080", HwInfoReadingType.Voltage, "GPU Core Voltage", "", "V", 0.925),
            new HwInfoReading("ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)", HwInfoReadingType.Voltage, "Vcore", "", "V", 1.3),
        ]);

        Assert.Equal(
            ["CPU [#0]: AMD Ryzen 9 7950X", "CPU [#0]: AMD Ryzen 9 7950X", "GPU [#1]: NVIDIA GeForce RTX 4080", "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)"],
            readings.Select(r => r.Device));
    }

    [Fact]
    public void Voltages_become_volt_readings_on_their_hardware()
    {
        var readings = HwInfoSharedMemory.ToHardware(
        [
            new HwInfoReading("CPU [#0]: AMD Ryzen 9 7950X: Enhanced", HwInfoReadingType.Voltage, "CPU Core Voltage (SVI3 TFN)", "", "V", 1.28),
            new HwInfoReading("ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)", HwInfoReadingType.Voltage, "Vcore", "", "V", 1.3),
        ]);

        Assert.Equal(
            [
                new HardwareReading(HardwareKind.Cpu, ReadingKind.Voltage, "CPU Core Voltage (SVI3 TFN)", 1.28) { Device = "CPU [#0]: AMD Ryzen 9 7950X" },
                new HardwareReading(HardwareKind.Other, ReadingKind.Voltage, "Vcore", 1.3) { Device = "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)" },
            ],
            readings);
    }

    [Fact]
    public void The_provider_keeps_the_readings_of_its_last_poll()
    {
        using var provider = new HwInfoProvider();
        var store = new SensorStore();
        Assert.Empty(provider.LastReadings);

        provider.Poll(store, Build(Sensors, Readings));

        Assert.Equal(Readings.Length, provider.LastReadings.Count);
        Assert.Equal(
            new RawReading(HardwareKind.Cpu, "CPU [#0]: AMD Ryzen 9 7950X", "Voltage", "CPU Core Voltage (SVI3 TFN)", 1.2, "V"),
            provider.LastReadings[8]);
        Assert.True(store.Snapshot().TryGet("cpu.voltage", out var voltage));
        Assert.Equal(1.2, voltage.Number);
    }

    [Fact]
    public void The_last_readings_keep_zeros_and_readings_the_key_map_does_not_take_and_the_keys_stay_the_same()
    {
        // What someone diagnosing a missing key needs to see: a voltage HWiNFO reads as 0, a current, and a reading in
        // a unit the key map doesn't convert, each as HWiNFO gives it, with its unit. A fan keeps its user's label.
        string[] sensors = ["CPU [#0]: AMD Ryzen 9 7950X: Enhanced", "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)"];
        Reading[] readings =
        [
            new(HwInfoReadingType.Voltage, 0, "CPU Core Voltage (SVI3 TFN)", "V", 0),
            new(HwInfoReadingType.Current, 0, "CPU Core Current (SVI3 TFN)", "A", 61.5),
            new(HwInfoReadingType.Other, 0, "Core Ratio", "x", 47.5),
            new(HwInfoReadingType.Fan, 1, "Chassis1", "RPM", 900, UserLabel: "Front Intake"),
            new(HwInfoReadingType.Voltage, 1, "Vcore", "V", 1.3),
        ];
        using var provider = new HwInfoProvider();
        var store = new SensorStore();

        provider.Poll(store, Build(sensors, readings));

        Assert.Equal(
            [
                new RawReading(HardwareKind.Cpu, "CPU [#0]: AMD Ryzen 9 7950X", "Voltage", "CPU Core Voltage (SVI3 TFN)", 0, "V"),
                new RawReading(HardwareKind.Cpu, "CPU [#0]: AMD Ryzen 9 7950X", "Current", "CPU Core Current (SVI3 TFN)", 61.5, "A"),
                new RawReading(HardwareKind.Cpu, "CPU [#0]: AMD Ryzen 9 7950X", "Other", "Core Ratio", 47.5, "x"),
                new RawReading(HardwareKind.Other, "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)", "Fan", "Front Intake", 900, "RPM"),
                new RawReading(HardwareKind.Other, "ASUS ROG STRIX X670E-E (Nuvoton NCT6799D)", "Voltage", "Vcore", 1.3, "V"),
            ],
            provider.LastReadings);
        // The keys are what the key map makes of the readings it takes, as before: HWiNFO's 0 V is a reading, so it wins.
        var keys = HardwareKeyMap.Map(HwInfoSharedMemory.ToHardware(HwInfoSharedMemory.Parse(Build(sensors, readings))));
        Assert.Equal(keys.Keys.Order(StringComparer.Ordinal), store.Snapshot().Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0, keys["cpu.voltage"]);
    }

    [Theory]
    [InlineData(0x44414544u, "HWiNFO has stopped sharing sensor data.")]
    [InlineData(0x12345678u, "This is not HWiNFO sensor shared memory.")]
    public void Wrong_signatures_are_rejected(uint signature, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => HwInfoSharedMemory.Parse(Build(Sensors, Readings, signature))).Message);

    [Fact]
    public void Truncated_memory_is_rejected()
    {
        var memory = Build(Sensors, Readings);

        Assert.Throws<InvalidDataException>(() => HwInfoSharedMemory.Parse(memory.AsSpan(0, 20)));
        Assert.Equal("HWiNFO shared memory has an unexpected layout.",
            Assert.Throws<InvalidDataException>(() => HwInfoSharedMemory.Parse(memory.AsSpan(0, memory.Length - 10))).Message);
    }
}
