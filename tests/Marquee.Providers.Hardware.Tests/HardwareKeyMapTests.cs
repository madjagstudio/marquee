namespace Marquee.Providers.Hardware.Tests;

public class HardwareKeyMapTests
{
    static HardwareReading R(HardwareKind hardware, ReadingKind kind, string label, double value) => new(hardware, kind, label, value);

    [Fact]
    public void Intel_and_nvidia_as_librehardwaremonitor_names_them()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Temperature, "Core Max", 80),
            R(HardwareKind.Cpu, ReadingKind.Temperature, "CPU Package", 76),
            R(HardwareKind.Cpu, ReadingKind.Load, "CPU Total", 23.5),
            R(HardwareKind.Cpu, ReadingKind.Clock, "Bus Speed", 100),
            R(HardwareKind.Cpu, ReadingKind.Clock, "P-Core #1", 5500),
            R(HardwareKind.Cpu, ReadingKind.Clock, "P-Core #2", 5800),
            R(HardwareKind.Cpu, ReadingKind.Power, "CPU Package", 125),
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 61),
            R(HardwareKind.Gpu, ReadingKind.Load, "GPU Core", 99),
            R(HardwareKind.Gpu, ReadingKind.Clock, "GPU Core", 2700),
            R(HardwareKind.Gpu, ReadingKind.Power, "GPU Package", 410),
            R(HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 9e9),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan 1", 1600),
            R(HardwareKind.Memory, ReadingKind.Load, "Memory", 55),
            R(HardwareKind.Memory, ReadingKind.Bytes, "Memory Used", 17e9),
            R(HardwareKind.Other, ReadingKind.Fan, "Fan #1", 1100),
        ]);

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["cpu.temp"] = 76, ["cpu.load"] = 23.5, ["cpu.clock"] = 5800, ["cpu.power"] = 125,
                ["gpu.temp"] = 61, ["gpu.load"] = 99, ["gpu.clock"] = 2700, ["gpu.power"] = 410, ["gpu.vram_used"] = 9e9,
                ["ram.used_pct"] = 55, ["ram.used"] = 17e9, ["fan.gpu_fan_1"] = 1600, ["fan.fan_1"] = 1100, ["gpu.fan"] = 1600,
            },
            keys);
    }

    [Fact]
    public void Amd_cpu_temperature_is_tctl()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Temperature, "Core (CCD1)", 60),
            R(HardwareKind.Cpu, ReadingKind.Temperature, "Core (Tctl/Tdie)", 72),
            R(HardwareKind.Cpu, ReadingKind.Power, "Package", 140),
        ]);

        Assert.Equal(72, keys["cpu.temp"]);
        Assert.Equal(140, keys["cpu.power"]);
    }

    [Fact]
    public void The_first_gpu_listed_wins()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 61),
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 45),
        ]);

        Assert.Equal(61, keys["gpu.temp"]);
    }

    [Fact]
    public void A_gpu_without_driver_sensors_falls_back_to_its_d3d_readings()
    {
        // What LibreHardwareMonitor reports for an AMD RX 7800 XT when it can't reach the GPU driver's sensors.
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Load, "D3D Copy", 3),
            R(HardwareKind.Gpu, ReadingKind.Load, "D3D 3D", 41),
            R(HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Used", 1.1e9),
        ]);

        Assert.Equal(41, keys["gpu.load"]);
        Assert.Equal(1.1e9, keys["gpu.vram_used"]);
    }

    [Fact]
    public void Readings_on_the_wrong_hardware_are_ignored_and_missing_keys_stay_absent()
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Other, ReadingKind.Temperature, "CPU Package", 50)]);

        Assert.Empty(keys);
    }

    [Fact]
    public void Ryzen_and_radeon_voltages_and_gpu_fan_as_librehardwaremonitor_names_them()
    {
        // A Ryzen 7 5800X and a Radeon RX 6800 XT, elevated with PawnIO: the sensor names LibreHardwareMonitorLib 0.9.6
        // gives them (Amd17Cpu, AmdGpu and the Super I/O chip's board configuration).
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Temperature, "Core (Tctl/Tdie)", 68),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "Core #1 VID", 1.4),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "Core (SVI2 TFN)", 1.356),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "SoC (SVI2 TFN)", 1.1),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 1.05),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU Memory", 1.35),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU SoC", 0.9),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan", 1450),
            R(HardwareKind.Other, ReadingKind.Voltage, "Vcore", 1.37),
            R(HardwareKind.Other, ReadingKind.Fan, "CPU Fan", 1100),
        ]);

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["cpu.temp"] = 68, ["cpu.voltage"] = 1.356, ["gpu.voltage"] = 1.05, ["gpu.fan"] = 1450,
                ["fan.gpu_fan"] = 1450, ["fan.cpu_fan"] = 1100,
            },
            keys);
    }

    [Fact]
    public void Intel_and_nvidia_voltages_and_gpu_fan_as_librehardwaremonitor_names_them()
    {
        // A Core i9-13900K with its integrated GPU and an RTX 4090. The provider lists the card with the most dedicated
        // memory first; the integrated GPU's "GPU Core" voltage must not win over the card's "GPU Core Voltage".
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Voltage, "CPU Core", 1.25),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "CPU Core #1", 1.24),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "CPU Core #2", 1.26),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core Voltage", 0.95),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan 1", 1600),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan 2", 1650),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 0.7),
            R(HardwareKind.Other, ReadingKind.Voltage, "Vcore", 1.27),
            R(HardwareKind.Other, ReadingKind.Voltage, "+12V", 12.1),
        ]);

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["cpu.voltage"] = 1.25, ["gpu.voltage"] = 0.95, ["gpu.fan"] = 1600,
                ["fan.gpu_fan_1"] = 1600, ["fan.gpu_fan_2"] = 1650,
            },
            keys);
    }

    [Theory]
    [InlineData("Core (SVI2 TFN)")] // LibreHardwareMonitor, AMD Zen to Zen 3
    [InlineData("VDDCR")] // LibreHardwareMonitor, AMD Zen 4 with PM table 0x540104
    [InlineData("CPU Core")] // LibreHardwareMonitor, Intel
    [InlineData("CPU Core Voltage (SVI2 TFN)")] // HWiNFO, AMD Zen 2 and Zen 3
    [InlineData("CPU Core Voltage (SVI3 TFN)")] // HWiNFO, AMD Zen 4 and later
    [InlineData("VR VCC Voltage (SVID VOUT)")] // HWiNFO, Intel
    [InlineData("Core VIDs (avg)")] // HWiNFO, the cores' requested voltages
    public void Each_cpu_core_voltage_label_is_cpu_voltage(string label)
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Cpu, ReadingKind.Voltage, label, 1.2)]);

        Assert.Equal(1.2, keys["cpu.voltage"]);
    }

    [Theory]
    [InlineData("Vcore")]
    [InlineData("VCore")]
    [InlineData("CPU Vcore")]
    [InlineData("CPU Core")]
    public void Without_a_cpu_reading_the_motherboards_core_voltage_is_cpu_voltage(string label)
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Voltage, "SoC (SVI2 TFN)", 1.1),
            R(HardwareKind.Other, ReadingKind.Voltage, "Vcore SoC", 1.05),
            R(HardwareKind.Other, ReadingKind.Voltage, label, 1.31),
        ]);

        Assert.Equal(1.31, keys["cpu.voltage"]);
    }

    [Fact]
    public void A_vid_is_cpu_voltage_only_when_nothing_measures_the_core()
    {
        var withVcore = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Voltage, "Core VIDs (avg)", 1.4),
            R(HardwareKind.Other, ReadingKind.Voltage, "Vcore", 1.31),
        ]);
        var vidOnly = HardwareKeyMap.Map([R(HardwareKind.Cpu, ReadingKind.Voltage, "Core VIDs (avg)", 1.4)]);

        Assert.Equal(1.31, withVcore["cpu.voltage"]);
        Assert.Equal(1.4, vidOnly["cpu.voltage"]);
    }

    [Theory]
    [InlineData("GPU Core")] // LibreHardwareMonitor, AMD and Intel
    [InlineData("GPU Core Voltage")] // LibreHardwareMonitor and HWiNFO, NVIDIA
    [InlineData("GPU Core Voltage (VDDCR_GFX)")] // HWiNFO, AMD
    public void Each_gpu_core_voltage_label_is_gpu_voltage(string label)
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Gpu, ReadingKind.Voltage, label, 1.05)]);

        Assert.Equal(1.05, keys["gpu.voltage"]);
    }

    const string Card = "NVIDIA GeForce RTX 4080";
    const string Integrated = "AMD Radeon(TM) Graphics";

    static HardwareReading On(string device, HardwareKind hardware, ReadingKind kind, string label, double value) =>
        new(hardware, kind, label, value) { Device = device };

    [Theory]
    [InlineData("gpu.temp", ReadingKind.Temperature, "GPU Temperature", "GPU Core")]
    [InlineData("gpu.load", ReadingKind.Load, "GPU Utilization", "GPU Core")]
    [InlineData("gpu.clock", ReadingKind.Clock, "GPU Shader Clock", "GPU Clock")]
    [InlineData("gpu.power", ReadingKind.Power, "Total Board Power (TBP)", "GPU Power")]
    [InlineData("gpu.vram_used", ReadingKind.Bytes, "GPU D3D Memory Dedicated", "GPU Memory Allocated")]
    public void Gpu_keys_choose_the_card_before_a_better_label_on_the_integrated_gpu(
        string key, ReadingKind kind, string cardLabel, string integratedLabel)
    {
        var keys = HardwareKeyMap.Map(
        [
            On(Integrated, HardwareKind.Gpu, kind, integratedLabel, 1),
            On(Card, HardwareKind.Gpu, kind, cardLabel, 50),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 0.5e9),
            On(Card, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 16e9),
        ]);

        Assert.Equal(50, keys[key]);
    }

    [Theory]
    [InlineData("GPU Package")]
    [InlineData("GPU Power")]
    [InlineData("Total Board Power (TBP)")]
    [InlineData("Total Graphics Power (TGP)")]
    public void Gpu_power_uses_the_first_available_label_in_preference_order(string bestAvailable)
    {
        string[] labels = ["GPU Package", "GPU Power", "Total Board Power (TBP)", "Total Graphics Power (TGP)"];
        var readings = labels.SkipWhile(label => label != bestAvailable)
            .Select((label, index) => R(HardwareKind.Gpu, ReadingKind.Power, label, 50 + index))
            .Reverse().ToList();

        Assert.Equal(50, HardwareKeyMap.Map(readings)["gpu.power"]);
    }

    [Fact]
    public void Gpu_voltage_comes_from_the_gpu_listed_first_even_when_another_has_a_label_ranked_higher()
    {
        // The card is listed first, but the integrated GPU after it reports AMD's label, which the rule ranks above
        // NVIDIA's. Taking the device first, then its best label, keeps gpu.voltage on the card.
        var keys = HardwareKeyMap.Map(
        [
            On(Card, HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 0.7),
            On(Card, HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core Voltage", 0.9),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core Voltage (VDDCR_GFX)", 1.1),
        ]);

        Assert.Equal(0.9, keys["gpu.voltage"]); // the card's best label, not its first reading
    }

    [Fact]
    public void Librehardwaremonitor_takes_the_cards_temperature_voltage_and_fan_regardless_of_device_order()
    {
        // A Ryzen 9 7950X's integrated GPU and a Radeon RX 7900 XTX: LibreHardwareMonitor names both GPUs' core
        // voltage "GPU Core". The provider lists the GPU with the most dedicated memory first; listed the other way
        // round, the card's dedicated memory still makes it the one gpu.temp, gpu.voltage and gpu.fan come from.
        HardwareReading[] card =
        [
            On("AMD Radeon RX 7900 XTX", HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 55),
            On("AMD Radeon RX 7900 XTX", HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 1.05),
            On("AMD Radeon RX 7900 XTX", HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan", 1450),
            On("AMD Radeon RX 7900 XTX", HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 24e9),
        ];
        HardwareReading[] integrated =
        [
            On(Integrated, HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 48),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 1.2),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Total", 0.5e9),
        ];

        var cardFirst = HardwareKeyMap.Map([.. card, .. integrated]);
        var integratedFirst = HardwareKeyMap.Map([.. integrated, .. card]);

        Assert.Equal((1.05, 1450), (cardFirst["gpu.voltage"], cardFirst["gpu.fan"]));
        Assert.Equal((1.05, 1450), (integratedFirst["gpu.voltage"], integratedFirst["gpu.fan"]));
        // Temperature also follows the preferred card, even when the integrated GPU is listed first.
        Assert.Equal(55, cardFirst["gpu.temp"]);
        Assert.Equal(55, integratedFirst["gpu.temp"]);
    }

    [Fact]
    public void Gpus_without_dedicated_memory_readings_keep_the_order_they_are_listed_in()
    {
        var keys = HardwareKeyMap.Map(
        [
            On("First", HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan 2", 1200),
            On("Second", HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core Voltage (VDDCR_GFX)", 1.1),
            On("Second", HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan 1", 900),
            On("First", HardwareKind.Gpu, ReadingKind.Voltage, "GPU Core", 0.8),
        ]);

        Assert.Equal(0.8, keys["gpu.voltage"]);
        Assert.Equal(1200, keys["gpu.fan"]);
    }

    [Fact]
    public void Gpu_fan_is_the_first_gpu_fan_and_every_fan_keeps_its_fan_key()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Other, ReadingKind.Fan, "System Fan #1", 900),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan1", 0),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan2", 1500),
            R(HardwareKind.Gpu, ReadingKind.Fan, "GPU Fan", 1200),
        ]);

        // A fan stopped at idle reads 0 RPM, which is a real speed.
        Assert.Equal(0, keys["gpu.fan"]);
        Assert.Equal(0, keys["fan.gpu_fan1"]);
        Assert.Equal(1500, keys["fan.gpu_fan2"]);
        Assert.Equal(1200, keys["fan.gpu_fan"]);
        Assert.Equal(900, keys["fan.system_fan_1"]);
    }

    [Fact]
    public void Without_voltages_or_a_gpu_fan_the_new_keys_stay_absent()
    {
        // What an unelevated LibreHardwareMonitor reports: no CPU voltages, and this card reports no fan.
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Load, "CPU Total", 12),
            R(HardwareKind.Gpu, ReadingKind.Load, "D3D 3D", 41),
            R(HardwareKind.Other, ReadingKind.Fan, "GPU Fan", 800),
        ]);

        Assert.Equal(["cpu.load", "fan.gpu_fan", "gpu.load"], keys.Keys.Order(StringComparer.Ordinal));
    }

    const double GiB = 1024.0 * 1024 * 1024;

    [Fact]
    public void Hotspot_and_memory_as_librehardwaremonitor_names_them_on_a_radeon_rx_7800_xt()
    {
        // From `marquee sensors --raw` on a Ryzen 7 9800X3D with a Radeon RX 7800 XT (memory in GB, converted).
        var keys = HardwareKeyMap.Map(
        [
            On("AMD Radeon RX 7800 XT", HardwareKind.Gpu, ReadingKind.Temperature, "GPU Core", 30),
            On("AMD Radeon RX 7800 XT", HardwareKind.Gpu, ReadingKind.Temperature, "GPU Hot Spot", 37),
            On("AMD Radeon RX 7800 XT", HardwareKind.Gpu, ReadingKind.Temperature, "GPU Memory", 36),
            On("Total Memory", HardwareKind.Memory, ReadingKind.Load, "Memory", 83.19),
            On("Total Memory", HardwareKind.Memory, ReadingKind.Bytes, "Memory Used", 26 * GiB),
            On("Total Memory", HardwareKind.Memory, ReadingKind.Bytes, "Memory Available", 5 * GiB),
        ]);

        Assert.Equal(
            new Dictionary<string, double>
            {
                ["gpu.temp"] = 30, ["gpu.hotspot"] = 37,
                ["ram.used_pct"] = 83.19, ["ram.used"] = 26 * GiB, ["ram.available"] = 5 * GiB, ["ram.total"] = 31 * GiB,
            },
            keys);
    }

    [Fact]
    public void Memory_as_hwinfo_names_it()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Memory, ReadingKind.Load, "Physical Memory Load", 40),
            R(HardwareKind.Memory, ReadingKind.Bytes, "Physical Memory Used", 12 * GiB),
            R(HardwareKind.Memory, ReadingKind.Bytes, "Physical Memory Available", 20 * GiB),
        ]);

        Assert.Equal((12 * GiB, 20 * GiB, 32 * GiB), (keys["ram.used"], keys["ram.available"], keys["ram.total"]));
    }

    [Theory]
    [InlineData("GPU Hot Spot")] // LibreHardwareMonitor, NVIDIA and AMD
    [InlineData("GPU Hot Spot Temperature")] // HWiNFO, NVIDIA and AMD
    public void Each_gpu_hotspot_label_is_gpu_hotspot(string label)
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Gpu, ReadingKind.Temperature, label, 81)]);

        Assert.Equal(81, keys["gpu.hotspot"]);
    }

    [Fact]
    public void Gpu_hotspot_comes_from_the_card_even_when_an_integrated_gpu_is_listed_first()
    {
        var keys = HardwareKeyMap.Map(
        [
            On(Integrated, HardwareKind.Gpu, ReadingKind.Temperature, "GPU Hot Spot", 52),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 0.5 * GiB),
            On(Card, HardwareKind.Gpu, ReadingKind.Temperature, "GPU Hot Spot", 84),
            On(Card, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 16 * GiB),
        ]);

        Assert.Equal(84, keys["gpu.hotspot"]);
    }

    [Fact]
    public void Memory_temperatures_are_not_the_hotspot()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Memory", 36),
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Memory Junction", 70),
            R(HardwareKind.Gpu, ReadingKind.Temperature, "GPU Memory Junction Temperature", 70),
        ]);

        Assert.Empty(keys);
    }

    [Fact]
    public void Without_available_memory_ram_total_and_ram_available_stay_absent()
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Memory, ReadingKind.Bytes, "Memory Used", 17e9)]);

        Assert.Equal(["ram.used"], keys.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Without_used_memory_ram_total_stays_absent()
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Memory, ReadingKind.Bytes, "Memory Available", 5e9)]);

        Assert.Equal(["ram.available"], keys.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Voltages_that_are_not_core_voltages_are_ignored()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Cpu, ReadingKind.Voltage, "SoC (SVI2 TFN)", 1.1),
            R(HardwareKind.Cpu, ReadingKind.Voltage, "VDDCR SoC", 1.05),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "GPU Memory", 1.35),
            R(HardwareKind.Gpu, ReadingKind.Voltage, "12VHPWR Pin 1", 12.1),
            R(HardwareKind.Other, ReadingKind.Voltage, "+12V", 12.1),
            R(HardwareKind.Other, ReadingKind.Voltage, "Voltage", 12.6),
        ]);

        Assert.Empty(keys);
    }

    const double MiB = 1024.0 * 1024;
    const string Radeon = "AMD Radeon RX 7800 XT";

    [Fact]
    public void Vram_as_librehardwaremonitor_names_it_on_a_radeon_rx_7800_xt()
    {
        // From `marquee sensors --raw`: the driver's and Direct3D's figures, and a "GPU Memory" load that is the memory
        // controller's activity, not how full the memory is.
        var keys = HardwareKeyMap.Map(
        [
            On(Radeon, HardwareKind.Gpu, ReadingKind.Load, "GPU Memory", 1),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Free", 12656.9453 * MiB),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Total", 16176.8281 * MiB),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Used", 3519.8828 * MiB),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Free", 12849 * MiB),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 16368 * MiB),
            On(Radeon, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 3519 * MiB),
        ]);

        Assert.Equal(16368 * MiB, keys["gpu.vram_total"]);
        Assert.Equal(12849 * MiB, keys["gpu.vram_free"]);
        Assert.Equal(3519.0 / 16368 * 100, keys["gpu.vram_used_pct"], 9);
        Assert.Equal(3519 * MiB, keys["gpu.vram_used"]);
    }

    [Fact]
    public void Direct3d_figures_are_used_when_the_driver_reports_none()
    {
        // Used and total only: free is the difference.
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Used", 4096 * MiB),
            R(HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Total", 16384 * MiB),
        ]);

        Assert.Equal(16384 * MiB, keys["gpu.vram_total"]);
        Assert.Equal(12288 * MiB, keys["gpu.vram_free"]);
        Assert.Equal(25, keys["gpu.vram_used_pct"], 9);
    }

    [Fact]
    public void Vram_as_hwinfo_names_it_has_its_size_worked_out()
    {
        var keys = HardwareKeyMap.Map(
        [
            On("GPU [#0]: NVIDIA GeForce RTX 4080", HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Allocated", 4096 * MiB),
            On("GPU [#0]: NVIDIA GeForce RTX 4080", HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Available", 12288 * MiB),
        ]);

        Assert.Equal(16384 * MiB, keys["gpu.vram_total"]);
        Assert.Equal(12288 * MiB, keys["gpu.vram_free"]);
        Assert.Equal(25, keys["gpu.vram_used_pct"], 9);
    }

    [Fact]
    public void Vram_comes_from_the_card_even_when_an_integrated_gpu_is_listed_first()
    {
        var keys = HardwareKeyMap.Map(
        [
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 1 * MiB),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Free", 511 * MiB),
            On(Integrated, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 512 * MiB),
            On(Card, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 8192 * MiB),
            On(Card, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Free", 8192 * MiB),
            On(Card, HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 16384 * MiB),
        ]);

        Assert.Equal((16384 * MiB, 8192 * MiB, 50.0), (keys["gpu.vram_total"], keys["gpu.vram_free"], keys["gpu.vram_used_pct"]));
    }

    [Fact]
    public void With_only_used_memory_the_vram_size_free_and_percentage_stay_absent()
    {
        var keys = HardwareKeyMap.Map([R(HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Allocated", 4096 * MiB)]);

        Assert.Equal(["gpu.vram_used"], keys.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Figures_from_different_families_are_not_combined()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 3519 * MiB),
            R(HardwareKind.Gpu, ReadingKind.Bytes, "D3D Dedicated Memory Total", 16176 * MiB),
        ]);

        Assert.Equal(["gpu.vram_used"], keys.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_zero_size_gives_no_percentage()
    {
        var keys = HardwareKeyMap.Map(
        [
            R(HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Used", 0),
            R(HardwareKind.Gpu, ReadingKind.Bytes, "GPU Memory Total", 0),
        ]);

        Assert.False(keys.ContainsKey("gpu.vram_used_pct"));
    }

    [Theory]
    [InlineData("CPU Fan", "cpu_fan")]
    [InlineData("Fan #1", "fan_1")]
    [InlineData("  Pump--A  ", "pump_a")]
    [InlineData("Chassis1", "chassis1")]
    public void Slug(string label, string slug) => Assert.Equal(slug, HardwareKeyMap.Slug(label));
}
