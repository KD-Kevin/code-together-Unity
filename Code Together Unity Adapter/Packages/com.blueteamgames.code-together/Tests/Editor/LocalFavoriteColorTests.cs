using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalFavoriteColorTests
    {
        [TestCase("Royal Blue", "Gold", "Royal Blue")]
        [TestCase("Black", "Gold", "Black")]
        [TestCase("Light Gray", null, "Light Gray")]
        [TestCase("", "Gold", "Gold")]
        [TestCase("Unknown color", "Gold", "Gold")]
        [TestCase("Unknown color", "Unknown previous color", ParticipantPalette.DefaultName)]
        public void ResolvesSavedPresetWithFallbacks(string saved, string previousSelection, string expected)
        {
            Assert.That(LocalFavoriteColor.Resolve(saved, previousSelection), Is.EqualTo(expected));
        }
    }
}
