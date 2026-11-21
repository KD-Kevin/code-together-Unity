using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class LocalJoinEndpointTests
    {
        [TestCase("  studio.local  ", 8080, "studio.local")]
        [TestCase("localhost", 1, "localhost")]
        [TestCase("192.168.0.7", 65535, "192.168.0.7")]
        [TestCase("[2001:db8::1]", 8080, "2001:db8::1")]
        public void ValidAddressesAndPortsAreAccepted(string address, int port, string expected)
        {
            Assert.That(LocalJoinEndpoint.Validate(address, port, out string normalized), Is.Null);
            Assert.That(normalized, Is.EqualTo(expected));
        }

        [TestCase("", 8080)]
        [TestCase("https://studio.local", 8080)]
        [TestCase("studio.local:8080", 8080)]
        [TestCase("[localhost]", 8080)]
        [TestCase("studio.local", 0)]
        [TestCase("studio.local", 65536)]
        public void InvalidAddressesOrPortsAreRejected(string address, int port)
        {
            Assert.That(LocalJoinEndpoint.Validate(address, port, out _), Is.Not.Null);
        }

        [TestCase("studio.local\n9042", "studio.local", 9042)]
        [TestCase("2001:db8::1\n8080", "2001:db8::1", 8080)]
        [TestCase("studio.local\n-1", "", LocalJoinEndpoint.DefaultPort)]
        [TestCase("", "", LocalJoinEndpoint.DefaultPort)]
        public void SavedValuesRestoreOnlyWhenValid(string saved, string expectedAddress, int expectedPort)
        {
            var endpoint = LocalJoinEndpoint.ReadSaved(saved);
            Assert.That(endpoint.Address, Is.EqualTo(expectedAddress));
            Assert.That(endpoint.Port, Is.EqualTo(expectedPort));
        }
    }
}
