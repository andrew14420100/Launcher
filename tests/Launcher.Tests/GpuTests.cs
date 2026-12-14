using System.Linq;
using GimzzyLauncher;
using Xunit;

namespace Launcher.Tests
{
    // The card that does the work, on desktops and laptops with the processor's graphics beside it.
    public class GpuTests
    {
        const long GB = 1L << 30;

        [Theory]
        [InlineData("NVIDIA", "NVIDIA GeForce RTX 4070 Laptop GPU", 8 * GB, true)]
        [InlineData("NVIDIA", "NVIDIA GeForce MX450", 2 * GB, true)]
        [InlineData("AMD", "AMD Radeon RX 7800 XT", 16 * GB, true)]
        [InlineData("AMD", "AMD Radeon(TM) RX 6600M", 8 * GB, true)]
        [InlineData("AMD", "AMD Radeon Pro W7600", 8 * GB, true)]
        [InlineData("AMD", "AMD Radeon(TM) Graphics", 512L << 20, false)]
        [InlineData("AMD", "AMD Radeon 780M", 4 * GB, false)]
        [InlineData("AMD", "AMD Radeon(TM) Vega 8 Graphics", 2 * GB, false)]
        [InlineData("Intel", "Intel(R) Arc(TM) A770 Graphics", 16 * GB, true)]
        [InlineData("Intel", "Intel(R) Arc(TM) B580 Graphics", 12 * GB, true)]
        [InlineData("Intel", "Intel(R) Arc(TM) Graphics", 128L << 20, false)]
        [InlineData("Intel", "Intel(R) UHD Graphics 770", 128L << 20, false)]
        [InlineData("Altro", "Microsoft Basic Display Adapter", 0, false)]
        public void Dedicated_cards_are_told_from_the_processors_graphics(string vendor, string name, long vram, bool discrete)
        {
            Assert.Equal(discrete, GpuKinds.Discrete(vendor, name, vram));
        }

        [Fact]
        public void An_Intel_Arc_beside_a_Ryzen_is_the_card_in_use()
        {
            var gpus = new[] { ("AMD", "AMD Radeon(TM) Graphics", 2 * GB), ("Intel", "Intel(R) Arc(TM) A750 Graphics", 8 * GB) };
            var main = gpus.OrderByDescending(g => GpuKinds.Rank(g.Item1, g.Item2, g.Item3)).ThenByDescending(g => g.Item3).First();
            Assert.Equal("Intel", main.Item1);
        }

        [Fact]
        public void A_laptop_RTX_wins_over_the_Ryzen_graphics_whatever_memory_they_report()
        {
            var gpus = new[] { ("AMD", "AMD Radeon 780M", 8 * GB), ("NVIDIA", "NVIDIA GeForce RTX 4060 Laptop GPU", 8 * GB) };
            var main = gpus.OrderByDescending(g => GpuKinds.Rank(g.Item1, g.Item2, g.Item3)).ThenByDescending(g => g.Item3).First();
            Assert.Equal("NVIDIA", main.Item1);
        }
    }
}
