using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace BlueTeamGames.CodeTogether.Tests
{
    public sealed class SharedProfileStoreTests
    {
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "CodeTogetherProfile-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_directory, true);
        }

        [Test]
        public void UsesTheSameLocalAppDataPathAsUnreal()
        {
            string expectedSuffix = Path.Combine("BlueTeamGames", "CodeTogether", "Profile");
            Assert.That(SharedProfileStore.GetProfileDirectory("Redirected", "Default"), Is.EqualTo(Path.Combine("Redirected", expectedSuffix)));
            Assert.That(SharedProfileStore.GetProfileDirectory("", "Default"), Is.EqualTo(Path.Combine("Default", expectedSuffix)));
        }

        [Test]
        public void UnityImportsLegacyValuesOnlyForMissingFields()
        {
            var store = new SharedProfileStore(_directory);
            Assert.That(store.TryWrite(SharedProfileStore.FavoriteColorFile, "Emerald"), Is.True);
            store.ImportLegacy("  Kevin  ", "Sky Blue");
            store.ImportLegacy("Another name", "Pink");

            Assert.That(store.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Kevin"));
            Assert.That(store.Read(SharedProfileStore.FavoriteColorFile), Is.EqualTo("Emerald"));
        }

        [Test]
        public void ReadsUnrealFormatAndUpdatesEachFieldIndependently()
        {
            const string displayName = "\u00C9lodie \U0001F680";
            string namePath = Path.Combine(_directory, "DisplayName.txt");
            string colorPath = Path.Combine(_directory, "FavoriteColor.txt");
            File.WriteAllBytes(namePath, Encoding.UTF8.GetBytes(displayName));
            File.WriteAllBytes(colorPath, Encoding.UTF8.GetBytes("Light Purple"));

            var unity = new SharedProfileStore(_directory);
            var otherEditor = new SharedProfileStore(_directory);
            Assert.That(unity.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo(displayName));
            Assert.That(unity.TryWrite(SharedProfileStore.FavoriteColorFile, "Navy"), Is.True);
            Assert.That(File.ReadAllBytes(colorPath), Is.EqualTo(Encoding.UTF8.GetBytes("Navy")));
            Assert.That(otherEditor.TryWrite(SharedProfileStore.DisplayNameFile, "Kevin"), Is.True);
            Assert.That(unity.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Kevin"));
            Assert.That(unity.Read(SharedProfileStore.FavoriteColorFile), Is.EqualTo("Navy"));
            Assert.That(Directory.GetFiles(_directory), Has.Length.EqualTo(2));
        }

        [Test]
        public void InitialImportCannotReplaceAPublishedValue()
        {
            var store = new SharedProfileStore(_directory);
            Assert.That(store.TryWrite(SharedProfileStore.DisplayNameFile, "Unreal"), Is.True);
            Assert.That(store.TryWrite(SharedProfileStore.DisplayNameFile, "Old Unity", false), Is.False);
            Assert.That(store.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Unreal"));
            Assert.That(Directory.GetFiles(_directory), Has.Length.EqualTo(1));
        }

        [Test]
        public void RepeatedReadsPickUpOtherWindowsWithoutChangingOtherFields()
        {
            var editingWindow = new SharedProfileStore(_directory);
            var otherWindow = new SharedProfileStore(_directory);
            Assert.That(editingWindow.TryWrite(SharedProfileStore.DisplayNameFile, "Mina"), Is.True);
            Assert.That(editingWindow.TryWrite(SharedProfileStore.FavoriteColorFile, "Gold"), Is.True);
            Assert.That(otherWindow.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Mina"));

            Assert.That(otherWindow.TryWrite(SharedProfileStore.DisplayNameFile, "Alex"), Is.True);
            Assert.That(editingWindow.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Alex"));
            Assert.That(editingWindow.TryWrite(SharedProfileStore.FavoriteColorFile, "Crimson Red"), Is.True);
            Assert.That(otherWindow.Read(SharedProfileStore.FavoriteColorFile), Is.EqualTo("Crimson Red"));
            Assert.That(otherWindow.Read(SharedProfileStore.DisplayNameFile), Is.EqualTo("Alex"));
        }

    }
}
