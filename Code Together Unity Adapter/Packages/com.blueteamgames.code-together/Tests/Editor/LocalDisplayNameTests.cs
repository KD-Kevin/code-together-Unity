using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalDisplayNameTests
    {
        [TestCase("  Alex Kim  ", "Alex Kim")]
        [TestCase("Élodie 星", "Élodie 星")]
        public void ValidNamesAreTrimmedWithoutChangingTheirContents(string input, string expected)
        {
            Assert.That(LocalDisplayName.TryNormalize(input, out string name), Is.True);
            Assert.That(name, Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void BlankNamesAreRejected(string input)
        {
            Assert.That(LocalDisplayName.TryNormalize(input, out _), Is.False);
        }

        [Test]
        public void MaximumLengthIsCheckedAfterTrimming()
        {
            string name = new string('a', LocalDisplayName.MaxLength);
            Assert.That(LocalDisplayName.TryNormalize(" " + name + " ", out string trimmed), Is.True);
            Assert.That(trimmed, Is.EqualTo(name));
            Assert.That(LocalDisplayName.TryNormalize(name + "a", out _), Is.False);
        }
    }
}
